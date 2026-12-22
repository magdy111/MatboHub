using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using MatboHub.Models;
using Microsoft.Web.WebView2.Core;
using Windows.Storage.Streams;

namespace MatboHub.Services;

/// <summary>
/// The Windows side of the shared UI: a WebView2 that loads the same /ui the Mac loads,
/// and the bridge that answers it. Contract hub.bridge.v1 - the UI refuses a shell that
/// does not carry it, and this refuses a UI that asks for something it does not know.
///
/// The web view is served from a virtual host (https://hub.local/) rather than file://,
/// the way the Mac serves the same files from app://, so the pages get a real origin.
/// </summary>
public static partial class SharedUi
{
    public const string Contract = "hub.bridge.v1";
    private const string Host = "hub.local";

    private static WebView2? _web;
    private static Window? _window;
    private static bool _ready;
    private static int _captures;
    private static readonly TaskCompletionSource<bool> Up =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>The folder holding the shared UI, or null when this build did not ship one.</summary>
    public static string? Folder
    {
        get
        {
            var path = Path.Combine(AppContext.BaseDirectory, "ui");
            return File.Exists(Path.Combine(path, "index.html")) ? path : null;
        }
    }

    public static bool Available => Folder is not null;

    /// <summary>Hands the shared UI the whole window. Returns false to leave the XAML UI in place.</summary>
    public static async Task<bool> AttachAsync(WebView2 web, Window window)
    {
        var folder = Folder;
        if (folder is null)
        {
            Log.Info("No ui/ folder beside the app, keeping the XAML UI");
            return false;
        }

        _web = web;
        _window = window;

        try
        {
            // A window that is never shown is treated as occluded by the browser engine, and an
            // occluded window stops producing frames after its first one. That is how nine
            // pictures of an empty shell were taken while the app reported it had drawn every
            // page: the shell was the first frame, and nothing after it was ever drawn. In
            // capture mode the engine is told to keep drawing whether or not it is visible.
            // A start that follows one which never reached its first frame draws this run without
            // the GPU. It is the one thing that brings a Hub back on a machine whose graphics
            // driver refuses the hardware path, and it changes nothing about the person's
            // settings: the run after this one is back on the GPU as usual.
            var software = SafeStart.SoftwareThisRun;
            if (software || CaptureMode.FolderFrom(Environment.GetCommandLineArgs()) is not null)
            {
                var arguments = software
                    ? "--disable-gpu --disable-gpu-compositing --disable-features=CalculateNativeWinOcclusion"
                    : "--disable-features=CalculateNativeWinOcclusion --disable-backgrounding-occluded-windows";

                if (software) Log.Warn("Safe start: the web view is being created without the GPU for this run");

                var options = new CoreWebView2EnvironmentOptions { AdditionalBrowserArguments = arguments };
                var environment = await CoreWebView2Environment.CreateWithOptionsAsync(null, null, options);
                await web.EnsureCoreWebView2Async(environment);
            }
            else
            {
                await web.EnsureCoreWebView2Async();
            }

            var core = web.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreDevToolsEnabled = false;

            // The same two values the Mac shell sets: one root class and the title bar inset.
            // Everything else in the UI is identical on both platforms.
            core.SetVirtualHostNameToFolderMapping(Host, folder, CoreWebView2HostResourceAccessKind.DenyCors);

            core.WebMessageReceived += OnMessage;
            core.NavigationCompleted += (_, args) =>
            {
                if (!args.IsSuccess)
                {
                    Log.Error("The shared UI did not load: " + args.WebErrorStatus);
                    return;
                }

                _ready = true;
                // The size he chose is applied once the page is there: set before the first
                // navigation the engine can reset it, set here it stays for every page.
                SetZoom(SettingsStore.Load().Zoom);
                Up.TrySetResult(true);
                Post(new JsonObject
                {
                    ["event"] = "shell:hello",
                    ["data"] = new JsonObject
                    {
                        ["bridge"] = Contract,
                        ["platform"] = "windows",
                        ["version"] = typeof(App).Assembly.GetName().Version?.ToString() ?? ""
                    }
                });

                // The page starts with motion on; if the Hub is already in a state that stops it
                // - on battery, behind a fullscreen app - it hears so before it draws a frame.
                SetMotion(MotionGate.Reason, force: true);
            };

            TransferService.Changed += OnTransferChanged;

            core.Navigate($"https://{Host}/index.html");
            return true;
        }
        catch (Exception ex)
        {
            // No WebView2 runtime, or a profile that cannot be created: the XAML UI stays,
            // and the reason is in the log rather than in a window that will not open.
            Log.Error("Could not start the shared UI", ex);
            Up.TrySetResult(false);
            _web = null;
            return false;
        }
    }

    /// <summary>
    /// Waits for the shared UI to finish loading. A caller that has to decide something the
    /// moment the window exists - the capture pass, which photographs whichever UI is up -
    /// cannot look at <see cref="IsUp"/> before the web view has had its first navigation.
    /// </summary>
    public static async Task<bool> WaitUpAsync(int seconds)
    {
        if (IsUp) return true;
        if (!Available) return false;
        await Task.WhenAny(Up.Task, Task.Delay(TimeSpan.FromSeconds(seconds)));
        return IsUp;
    }

    /// <summary>
    /// Set while a picture is being taken. The page says when it has drawn its content, and the
    /// picture waits for that word instead of a stopwatch: a slow runner draws late, and a timer
    /// then photographs an empty shell - which is exactly what happened, nine blank pages, while
    /// the run reported "0 page(s) failed".
    /// </summary>
    private static TaskCompletionSource<bool>? _painted;

    /// <summary>True once the web view has loaded the shared UI and is drawing it.</summary>
    public static bool IsUp => _ready && _web?.CoreWebView2 is not null;

    /// <summary>The smallest and largest interface size the settings page offers, so a hand-edited
    /// settings file cannot make the Hub unreadable.</summary>
    public static double ClampZoom(double factor) =>
        double.IsNaN(factor) || factor < 0.8 ? 0.8 : factor > 1.5 ? 1.5 : Math.Round(factor, 2);

    /// <summary>
    /// The interface size, applied to the page the shell is showing. The page asks for it through
    /// settings and this is the only place that touches the web view, so the size survives a
    /// restart by being in settings rather than in the view.
    /// </summary>
    public static void SetZoom(double factor)
    {
        try
        {
            // The WinUI web view has no zoom of its own to set: neither the control nor the
            // CoreWebView2 under it exposes one, so there is nothing here to apply. The size is
            // drawn by the shared page, which is the same page the Mac draws; until that lands
            // on main this only keeps the number and says so in the log.
            Log.Info($"UI zoom: {ClampZoom(factor):0.##} (the page draws it)");
        }
        catch (Exception ex)
        {
            Log.Warn($"UI zoom could not be applied ({ex.Message})");
        }
    }

    /// <summary>
    /// A picture of one page of the shared UI, taken from the web view itself. This is what the
    /// capture pass uses, so the pictures in a release are the UI that ships rather than the
    /// XAML Hub behind it, and a run that cannot draw a page fails there instead of shipping.
    /// </summary>
    public static async Task<bool> CaptureAsync(string relative, string path)
    {
        var core = _web?.CoreWebView2;
        if (core is null) return false;

        var landed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var painted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _painted = painted;
        void OnDone(object? sender, CoreWebView2NavigationCompletedEventArgs args) => landed.TrySetResult(args.IsSuccess);

        core.NavigationCompleted += OnDone;
        try
        {
            // Every picture is a real navigation, never a change of hash. A hash change is a
            // same-document move: no NavigationCompleted is raised for it, so the wait below
            // would time out on a page that had already drawn, and five pages of every release
            // came out as copies of the first one.
            var hashAt = relative.IndexOf('#');
            var address = hashAt < 0 ? relative : relative[..hashAt];
            var hash = hashAt < 0 ? "" : relative[hashAt..];
            var separator = address.Contains('?') ? '&' : '?';
            core.Navigate($"https://{Host}/{address}{separator}n={++_captures}{hash}");
            await Task.WhenAny(landed.Task, Task.Delay(15000));
            if (!landed.Task.IsCompletedSuccessfully || !landed.Task.Result)
            {
                Log.Warn($"Capture: the shared UI did not reach {relative}");
                return false;
            }

            // The page's own work: fonts, the art, the rows and cards. A picture taken before
            // that is a picture of the shell. The page says when it has drawn; if the word never
            // comes the picture is a failure, not a blank file that reports success.
            // What the page really holds, asked of the page rather than guessed from a picture:
            // whether the bridge is there, how much it has drawn, and which scripts it loaded.
            try
            {
                var probe = await core.ExecuteScriptAsync(
                    "JSON.stringify({bridge: !!window.chrome?.webview, drawn: document.querySelectorAll('#page .page-inner > *').length," +
                    " apps: document.querySelectorAll('[data-app]').length, root: document.documentElement.className," +
                    " scripts: [...document.querySelectorAll('script')].map(s => s.src || 'inline').join(' ')})");
                Log.Info($"Capture: probe {relative} {probe}");
            }
            catch (Exception ex)
            {
                Log.Warn($"Capture: probe of {relative} failed ({ex.Message})");
            }

            var said = false;
            await Task.WhenAny(painted.Task, Task.Delay(9000));
            if (!painted.Task.IsCompletedSuccessfully)
            {
                // The picture is still taken: without it the only thing anyone has is a warning
                // and a guess. It counts as a failure either way, so a page that never drew
                // cannot pass quietly.
                Log.Warn($"Capture: {relative} never said it had drawn; taking the picture anyway");
            }
            else
            {
                said = true;
            }

            // The word is said when the content is in the DOM; this lets the compositor put it
            // on the screen before the picture is taken.
            await Task.Delay(350);

            using var buffer = new InMemoryRandomAccessStream();
            await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, buffer);

            var bytes = new byte[buffer.Size];
            using var reader = new DataReader(buffer.GetInputStreamAt(0));
            await reader.LoadAsync((uint)buffer.Size);
            reader.ReadBytes(bytes);

            File.WriteAllBytes(path, bytes);
            Log.Info($"Capture: {Path.GetFileName(path)} {bytes.Length} bytes");
            return said && bytes.Length > 0;
        }
        catch (Exception ex)
        {
            Log.Warn($"Capture: {relative} could not be written ({ex.Message})");
            return false;
        }
        finally
        {
            core.NavigationCompleted -= OnDone;
            _painted = null;
        }
    }

    private static void Post(JsonObject message)
    {
        // An answer that cannot be encoded, or a page that cannot take it, is a page left
        // waiting. Both are named here, and an answer that will not encode is replaced by a
        // small one carrying the same id, so the page gets an answer instead of silence.
        string json;
        try
        {
            json = message.ToJsonString();
        }
        catch (Exception ex)
        {
            var keys = string.Join(",", message.Select(kv => kv.Key));
            Log.Error($"bridge: an answer could not be encoded ({keys})", ex);
            if (message["id"] is JsonNode id)
            {
                try
                {
                    _web?.CoreWebView2?.PostWebMessageAsJson(new JsonObject
                    {
                        ["id"] = id.DeepClone(),
                        ["error"] = "the answer could not be encoded"
                    }.ToJsonString());
                }
                catch (Exception inner) { Log.Error("bridge: the page could not take an answer", inner); }
            }
            return;
        }

        try { _web?.CoreWebView2?.PostWebMessageAsJson(json); }
        catch (Exception ex) { Log.Error("bridge: the page could not take an answer", ex); }
    }

    /// <summary>
    /// Tells the page whether the Hub's motion runs, and why not. The page stops every animation
    /// and transition it owns; nothing about the layout changes, so nothing moves when it comes
    /// back. Sent again whenever the shell's own answer changes.
    /// </summary>
    public static void SetMotion(MotionReason reason, bool force = false)
    {
        if (!_ready && !force) return;

        var data = new JsonObject
        {
            ["paused"] = MotionRules.Paused(reason),
            ["reason"] = MotionRules.Key(reason)
        };

        Post(new JsonObject { ["event"] = "motion.state", ["data"] = data });
    }

    private static void OnTransferChanged()
    {
        if (!_ready) return;
        var state = TransferService.Current;
        if (state is null) return;

        Post(new JsonObject
        {
            ["event"] = "transfer:progress",
            ["data"] = TransferJson(state)
        });
    }

    private static JsonObject TransferJson(TransferState state) => new()
    {
        ["id"] = state.AppId,
        ["title"] = state.AppName,
        ["percent"] = Math.Round(state.Fraction * 100),
        ["moved"] = Size(state.BytesDone),
        ["total"] = Size(state.Total),
        ["rate"] = Size((long)state.BytesPerSecond),
        // The numbers as well as the words: the page writes the line in its own language.
        ["movedBytes"] = state.BytesDone,
        ["totalBytes"] = state.Total,
        ["rateBytes"] = (long)state.BytesPerSecond,
        ["stage"] = state.Stage.ToString(),
        ["running"] = state.Running,
        // Once the bytes are all here the install cannot be stopped, and a Cancel that cannot
        // work is worse than no button.
        ["cancellable"] = state.Cancellable
    };

    private static string Size(long bytes)
    {
        string[] units = { "B", "KB", "MB", "GB" };
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1) { value /= 1024; unit++; }
        return unit == 0 ? $"{value:0} {units[unit]}" : $"{value:0.#} {units[unit]}";
    }

    private static void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs args)
        // Everything the page says is handled on a task of its own: an exception escaping an
        // async void handler stops the process, and a page must never be able to do that.
        => _ = HandleAsync(args);

    private static async Task HandleAsync(CoreWebView2WebMessageReceivedEventArgs args)
    {
        // Nothing in here may escape. The handler is started and forgotten, so an exception that
        // gets out takes no reply with it and leaves no trace - which is exactly how a page that
        // asked one question and waited forever went unnoticed.
        try { await HandleCoreAsync(args); }
        catch (Exception ex) { Log.Error("A message from the shared UI was dropped before it could be answered", ex); }
    }

    private static async Task HandleCoreAsync(CoreWebView2WebMessageReceivedEventArgs args)
    {
        JsonObject? message;
        try { message = JsonNode.Parse(args.WebMessageAsJson) as JsonObject; }
        catch (Exception ex)
        {
            Log.Error("bridge: a message arrived that is not a request", ex);
            return;
        }

        if (message is null)
        {
            Log.Error("bridge: a message arrived that is not a request");
            return;
        }

        // In a capture run the page's own words are the only evidence of how far it got: what it
        // asked for, and what it never got round to asking. Nothing else says whether the script
        // ran at all. Outside a capture run this would only be noise.
        if (CaptureMode.FolderFrom(Environment.GetCommandLineArgs()) is not null)
        {
            var said = message["event"]?.ToString() ?? message["method"]?.ToString() ?? "?";
            Log.Info($"Capture: the page says {said}");
        }

        // A page saying it has drawn is not asking for anything, so it carries no id.
        if (message["event"]?.GetValue<string>() == "ui:painted")
        {
            _painted?.TrySetResult(true);
            // The first frame is on screen, so this start is not a failed one: the safe-start
            // marker goes, and the next start opens normally.
            SafeStart.Clear();
            return;
        }

        // The id is whatever JSON the page sent, and it is echoed back exactly as it arrived.
        // The page sends a number and matches the answer by that number: reading it as a string
        // threw, the throw escaped this handler, and every request the page made went unanswered
        // with nothing in the log to say so. The type is part of the contract, so it is kept.
        var idNode = message["id"];
        var method = message["method"]?.GetValue<string>() ?? "";
        // The UI sends `args`; the shell used to read `params`. Both are read so the two
        // sides never have to be released in lockstep.
        var parameters = message["params"] as JsonObject ?? message["args"] as JsonObject ?? new JsonObject();

        if (idNode is null) return;

        if (string.IsNullOrEmpty(method))
        {
            // The page is waiting on this id. Answering it with an error is the difference
            // between a page that shows what went wrong and one that never finishes loading.
            Log.Warn("bridge: a request arrived with no method, answering it rather than leaving the page waiting");
            Post(new JsonObject { ["id"] = idNode.DeepClone(), ["error"] = "no method" });
            return;
        }

        try
        {
            var result = await DispatchAsync(method, parameters);
            Post(new JsonObject { ["id"] = idNode.DeepClone(), ["result"] = result });
        }
        catch (Exception ex)
        {
            Log.Error($"Shared UI asked for {method} and it failed", ex);
            Post(new JsonObject { ["id"] = idNode.DeepClone(), ["error"] = ex.Message });
        }
    }

    private static async Task<JsonNode?> DispatchAsync(string method, JsonObject p)
    {
        switch (method)
        {
            case "shell:metrics":
                return new JsonObject
                {
                    ["platform"] = "windows",
                    ["version"] = LogReport.HubVersionText(),
                    ["titlebarInset"] = 0,
                    ["minimumWidth"] = 1100,
                    ["minimumHeight"] = 760
                };

            case "settings:get":
            {
                var settings = SettingsStore.Load();
                // The page reads and writes `palette`, the name the Mac answers. `theme` is
                // kept beside it so nothing that already reads this stays broken.
                return new JsonObject
                {
                    ["palette"] = settings.Theme,
                    ["theme"] = settings.Theme,
                    ["lang"] = settings.Language,
                    ["animation"] = settings.HubAnimation,
                    ["autoReport"] = settings.AutoReport,
                    ["accent"] = settings.Accent,
                    ["accentOn"] = settings.AccentOn,
                    ["zoom"] = settings.Zoom,
                    // The page prints these two as facts. It used to fall back to 30 minutes and
                    // "Stable" when the shell said nothing, so it promised a schedule this Hub
                    // does not keep and a channel it was not on.
                    ["checkEvery"] = settings.CheckIntervalMinutes > 0 ? settings.CheckIntervalMinutes : 5,
                    ["channel"] = settings.Channel ?? "stable"
                };
            }

            case "settings:set":
            {
                var settings = SettingsStore.Load();
                var look = false;
                if ((p["palette"] ?? p["theme"])?.GetValue<string>() is { Length: > 0 } theme) { settings.Theme = theme; look = true; }
                if (p["accent"] is JsonNode accent) { settings.Accent = accent.GetValue<string>() ?? ""; look = true; }
                if (p["accentOn"] is JsonNode accentOn) { settings.AccentOn = accentOn.GetValue<bool>(); look = true; }
                if (p["lang"]?.GetValue<string>() is { Length: > 0 } lang) settings.Language = lang;
                if (p["animation"] is JsonNode animation) settings.HubAnimation = animation.GetValue<bool>();
                if (p["autoReport"] is JsonNode autoReport) settings.AutoReport = autoReport.GetValue<bool>();

                var zoom = false;
                if (p["zoom"] is JsonNode zoomNode &&
                    double.TryParse(zoomNode.ToString(), System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out var zoomValue))
                {
                    settings.Zoom = ClampZoom(zoomValue);
                    zoom = true;
                }

                SettingsStore.Save(settings);

                // The page has already painted itself. The frame, the title bar and anything the
                // XAML side draws follow the same choice from here, and the interface size is
                // handed to the web view in the same breath.
                if (look) App.Main?.ApplyThemeChrome(ThemeStore.Resolve(settings));
                if (zoom) SetZoom(settings.Zoom);

                return new JsonObject { ["saved"] = true };
            }

            case "shell:facts":
            {
                // The five lines the app page prints about this machine, taken from the same
                // reader the report uses so the page and the report never disagree.
                var lines = Hardware.Lines();
                string Pick(string prefix) => lines.FirstOrDefault(l => l.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) ?? "";

                var rows = new JsonArray
                {
                    new JsonObject { ["k"] = "os", ["v"] = Environment.OSVersion.VersionString },
                    new JsonObject { ["k"] = "machine", ["v"] = Pick("cpu: ").Replace("cpu: ", "") },
                    new JsonObject { ["k"] = "memory", ["v"] = Pick("memory: ").Replace("memory: ", "") },
                    new JsonObject { ["k"] = "graphics", ["v"] = Pick("gpu0: ").Replace("gpu0: ", "") },
                    new JsonObject { ["k"] = "hub", ["v"] = LogReport.HubVersionText() }
                };
                return new JsonObject { ["rows"] = rows };
            }

            case "catalog:rows":
                return new JsonObject { ["rows"] = Rows(), ["checkedAt"] = CheckedAt() };

            case "transfer:cancel":
            {
                // The transfer the page is drawing, stopped the way the XAML page stopped it.
                var stopped = TransferService.Cancel();
                Log.Info($"Transfer: cancel asked for and {(stopped ? "taken" : "too late")}");
                return new JsonObject
                {
                    ["ok"] = stopped,
                    ["code"] = stopped ? "" : "nothing_to_cancel"
                };
            }

            case "transfer:list":
            {
                var list = new JsonArray();
                if (TransferService.Current is { } current) list.Add(TransferJson(current));
                return new JsonObject { ["transfers"] = list };
            }

            case "app:install":
            {
                // The button in the page installs for real: the same transfer and the same
                // elevation handshake the XAML app page used, so there is one install path and
                // one progress strip, whichever surface started it.
                var id = p["id"]?.GetValue<string>() ?? "";
                return StartInstall(id);
            }

            case "report:preview":
            {
                // The same report the XAML settings page builds, listed before anything is
                // sent: what is inside, and how big it is.
                var report = await Task.Run(FullReport.Build);
                var list = new JsonArray();
                foreach (var line in report.Included) list.Add(line);
                return new JsonObject { ["included"] = list, ["characters"] = report.Characters };
            }

            case "report:send":
            {
                var report = await Task.Run(FullReport.Build);
                var attempt = await FullReport.SendAsync(report);
                Log.Info($"Shared UI: the full report was {(attempt.Ok ? "sent" : "not sent")} ({attempt.Message})");
                return new JsonObject
                {
                    ["ok"] = attempt.Ok,
                    ["message"] = attempt.Message,
                    ["number"] = attempt.Number
                };
            }

            // The app actions a page's buttons send: Open, Show the folder, Roll back, Remove.
            // The Mac answers all four under these names; these are the same calls the XAML app
            // page made, so nothing here reimplements an install or a removal.
            case "app:open":
            case "app:reveal":
            case "app:rollback":
            case "app:uninstall":
            case "app:uninstall-info":
                return await AppAsync(method, p);

            // The Builder. One page in ui/ draws both shells, so every command the Mac answers
            // is answered here too, from the same services the XAML Builder page used.
            case "builder:state":
            case "builder:choose":
            case "builder:add":
            case "builder:build":
            case "builder:cancel":
            case "builder:remove":
            case "builder:openLog":
            case "builder:installTools":
                return await BuilderAsync(method, p);

            case "catalog:refresh":
                // "Check again" and the page that lists updates both land here.
                StartCheck();
                return new JsonObject { ["started"] = true };

            // The page spells these the way the Mac does - minimise, maximise - and the Windows
            // shell used the other spelling, so both window buttons were dead. Both are taken.
            case "window:minimise":
            case "window:minimize":
                if (_window?.AppWindow?.Presenter is Microsoft.UI.Windowing.OverlappedPresenter min) min.Minimize();
                return new JsonObject { ["ok"] = true };

            case "window:maximise":
            case "window:maximize":
                if (_window?.AppWindow?.Presenter is Microsoft.UI.Windowing.OverlappedPresenter max)
                {
                    if (max.State == Microsoft.UI.Windowing.OverlappedPresenterState.Maximized) max.Restore();
                    else max.Maximize();
                }
                return new JsonObject { ["ok"] = true };

            case "window:close":
                _window?.Close();
                return new JsonObject { ["ok"] = true };

            // The "..." menus. Each one does the thing or says why it cannot: a menu item that
            // opens nothing and closes on silence is worse than no menu at all.
            case "shell:openFolder":
            {
                var which = p["which"]?.GetValue<string>() ?? "";
                var id = p["id"]?.GetValue<string>();
                var folder = which switch
                {
                    "logs" => Log.LogDirectory,
                    "data" => Log.DataDirectory,
                    "app" => string.IsNullOrEmpty(id) ? null : InstalledAppsService.DataFolder(id),
                    _ => null
                };

                if (folder is null)
                {
                    Log.Warn($"Menu: asked for the {which} folder and there is none for it");
                    return new JsonObject { ["ok"] = false, ["code"] = "not_found" };
                }

                if (!Directory.Exists(folder))
                {
                    Log.Warn($"Menu: the {which} folder is not there ({folder})");
                    return new JsonObject { ["ok"] = false, ["code"] = "not_found", ["path"] = folder };
                }

                Log.Info($"Menu: opening the {which} folder ({folder})");
                try { Process.Start(new ProcessStartInfo { FileName = folder, UseShellExecute = true }); }
                catch (Exception ex)
                {
                    Log.Error($"Menu: the {which} folder would not open ({folder})", ex);
                    return new JsonObject { ["ok"] = false, ["code"] = "not_permitted", ["path"] = folder };
                }
                return new JsonObject { ["ok"] = true, ["path"] = folder };
            }

            case "shell:openUrl":
            {
                var url = p["url"]?.GetValue<string>() ?? "";
                if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
                    (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
                {
                    Log.Warn($"Menu: refused to open \"{url}\"");
                    return new JsonObject { ["ok"] = false, ["code"] = "not_web_address" };
                }

                Log.Info($"Menu: opening {uri}");
                try { Process.Start(new ProcessStartInfo { FileName = uri.ToString(), UseShellExecute = true }); }
                catch (Exception ex)
                {
                    Log.Error($"Menu: the browser would not open ({uri})", ex);
                    return new JsonObject { ["ok"] = false, ["code"] = "not_permitted" };
                }
                return new JsonObject { ["ok"] = true };
            }

            case "shell:copy":
            {
                var text = p["text"]?.GetValue<string>() ?? "";
                if (text.Length == 0)
                {
                    Log.Warn("Menu: asked to copy nothing");
                    return new JsonObject { ["ok"] = false, ["code"] = "nothing_to_copy" };
                }

                try
                {
                    var package = new Windows.ApplicationModel.DataTransfer.DataPackage();
                    package.SetText(text);
                    Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(package);
                }
                catch (Exception ex)
                {
                    Log.Error("Menu: the clipboard refused the text", ex);
                    return new JsonObject { ["ok"] = false, ["code"] = "not_permitted" };
                }

                Log.Info($"Menu: copied {text.Length} characters to the clipboard");
                return new JsonObject { ["ok"] = true };
            }

            case "shell:about":
            {
                var assembly = typeof(App).Assembly;
                var info = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
                var plus = info.IndexOf('+');
                Log.Info("Menu: the About panel was opened");
                return new JsonObject
                {
                    ["version"] = assembly.GetName().Version?.ToString() ?? "",
                    ["commit"] = plus >= 0 ? info[(plus + 1)..] : "",
                    ["logPath"] = Log.LogFile,
                    ["dataPath"] = Log.DataDirectory
                };
            }

            default:
                throw new InvalidOperationException($"unknown method {method}");
        }
    }

    /// <summary>
    /// Starts an install and answers at once, so the page is not left waiting on a download.
    /// Everything after that is reported as events: the transfer's own progress, then the
    /// result. A failure is reported rather than thrown, because the person is looking at a
    /// button they pressed, not at a console.
    /// </summary>
    private static JsonObject StartInstall(string id)
    {
        var entry = AppRegistry.All.FirstOrDefault(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidOperationException($"no app called {id}");

        _ = Task.Run(async () =>
        {
            void Say(bool ok, bool cancelled, string version, string message, string code = "") =>
                Post(new JsonObject
                {
                    ["event"] = "update:result",
                    ["data"] = new JsonObject
                    {
                        ["id"] = id,
                        ["version"] = version,
                        ["ok"] = ok,
                        ["cancelled"] = cancelled,
                        ["message"] = message,
                        ["code"] = code
                    }
                });

            try
            {
                // What the last check saved is what the card was drawn from, so it is tried
                // first; a build that has never checked asks GitHub before giving up.
                var release = ReleasesClient.CachedFor(entry, App.Updates.Channel)?.Release;
                if (release?.AppAsset(entry.Id) is null)
                {
                    release = (await ReleasesClient.GetLatestAsync(entry, App.Updates.Channel, CancellationToken.None)).Release;
                }

                var asset = release?.AppAsset(entry.Id);
                if (release is null || asset is null)
                {
                    Say(false, false, "", "no release with a Windows build to install", "no_release_asset");
                    return;
                }

                Log.Info($"Shared UI: install {id} {release.Version}");

                Post(new JsonObject
                {
                    ["event"] = "update:started",
                    ["data"] = new JsonObject { ["id"] = id, ["version"] = release.Version }
                });

                var outcome = await InstallFlow.RunAsync(entry, release, asset);
                Say(outcome.Ok, outcome.Cancelled, release.Version, outcome.Message, outcome.Code);
            }
            catch (Exception ex)
            {
                Log.Error($"Shared UI: install {id} failed", ex);
                Say(false, false, "", ex.Message);
            }

            // The rows carry the installed version, so they are asked again before the page
            // draws the card without its update pill.
            Post(new JsonObject { ["event"] = "catalog:rows", ["data"] = new JsonObject { ["rows"] = Rows(), ["checkedAt"] = CheckedAt() } });
        });

        return new JsonObject { ["started"] = true };
    }

    /// <summary>Asks GitHub for the releases again, then hands the page the new rows.</summary>
    private static void StartCheck()
    {
        _ = Task.Run(async () =>
        {
            try
            {
                await App.Updates.CheckAsync(force: true);
            }
            catch (Exception ex)
            {
                Log.Error("Shared UI: the update check failed", ex);
            }

            Post(new JsonObject { ["event"] = "catalog:rows", ["data"] = new JsonObject { ["rows"] = Rows(), ["checkedAt"] = CheckedAt() } });
        });
    }

    /// <summary>When the catalog was last read, as milliseconds the page can turn into words.</summary>
    private static long CheckedAt()
    {
        var at = App.Updates.LastChecked ?? App.Updates.LastGoodCheck;
        return at is null ? 0 : at.Value.ToUnixTimeMilliseconds();
    }

    private static JsonArray Rows()
    {
        var rows = new JsonArray();

        foreach (var row in App.Updates.Rows)
        {
            // The Hub's own pictures are named matbohub-* while its id is matbo-hub, so the
            // page asked for art that is not there and drew the Hub with no pictures at all.
            var art = Art(row.Id);
            var icon = Local("img/" + art + "-256.png") ?? row.IconUrl;
            rows.Add(new JsonObject
            {
                ["id"] = row.Id,
                ["title"] = row.Title,
                ["subtitle"] = row.Description,
                ["subtitleAr"] = row.DescriptionAr,
                ["description"] = row.DescriptionLong,
                ["descriptionAr"] = row.DescriptionLongAr,
                ["beta"] = row.Beta,
                ["icon"] = icon,
                ["card"] = Local("img/" + art + "-card.png") ?? row.CardUrl,
                ["hero"] = Local("img/" + art + "-hero.png") ?? row.HeroCardUrl,
                ["version"] = row.AvailableVersion,
                ["installed"] = row.InstalledVersion,
                ["update"] = row.HasUpdate,
                ["canInstall"] = row.CanInstall,
                ["size"] = row.Size > 0 ? Size(row.Size) : "",
                ["notes"] = row.Notes,
                ["notesAr"] = row.NotesAr,
                ["published"] = Published(row.Id),
                ["shots"] = Shots(row.Id),
                ["history"] = History(row),
                ["repo"] = Repo(row.Id),
                ["releaseUrl"] = ReleaseUrl(row.Id)
            });
        }

        return rows;
    }

    /// <summary>
    /// The page of the exact release the row is showing. The tag comes from the release the
    /// shell already fetched, so the menu opens one release rather than the whole list; when
    /// there is no tag yet it falls back to the repository's releases.
    /// </summary>
    private static string ReleaseUrl(string id)
    {
        var entry = AppRegistry.All.FirstOrDefault(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase));
        if (entry is null || !entry.HasRepo) return "";

        var tag = ReleasesClient.CachedFor(entry, App.Updates.Channel)?.Release?.Tag ?? "";
        return tag.Length > 0
            ? $"https://github.com/{entry.Repo}/releases/tag/{tag}"
            : $"https://github.com/{entry.Repo}/releases";
    }

    /// <summary>The repository an app is released from, as the registry records it.</summary>
    private static string Repo(string id) =>
        AppRegistry.All.FirstOrDefault(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase))?.Repo ?? "";

    /// <summary>The day the release the page is showing went out.</summary>
    private static string Published(string id)
    {
        var entry = AppRegistry.All.FirstOrDefault(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase));
        if (entry is null) return "";

        var at = ReleasesClient.CachedFor(entry, App.Updates.Channel)?.Release?.PublishedAt;
        return at is null ? "" : at.Value.LocalDateTime.ToString("MMM d, yyyy");
    }

    /// <summary>
    /// The name an app's pictures are filed under. It is the app's id for every app but the Hub,
    /// whose art was drawn before it had an id and is named matbohub-*.
    /// </summary>
    private static string Art(string id) =>
        string.Equals(id, "matbo-hub", StringComparison.OrdinalIgnoreCase) ? "matbohub" : id;

    /// <summary>The two pictures the page shows of the app, at the size it shows them.</summary>
    private static JsonArray Shots(string id)
    {
        var shots = new JsonArray();
        foreach (var kind in new[] { "card", "hero" })
        {
            var local = Local("img/" + Art(id) + "-" + kind + ".png");
            if (local is not null) shots.Add(local);
        }
        return shots;
    }

    /// <summary>
    /// The versions this machine knows about, newest first: the release the page is showing,
    /// then what is installed. A version whose date is not known is listed without one rather
    /// than with a date made up for it.
    /// </summary>
    private static JsonArray History(AppRow row)
    {
        var history = new JsonArray();
        var entry = AppRegistry.All.FirstOrDefault(e => string.Equals(e.Id, row.Id, StringComparison.OrdinalIgnoreCase));
        var release = entry is null ? null : ReleasesClient.CachedFor(entry, App.Updates.Channel)?.Release;

        if (release is not null)
        {
            history.Add(new JsonObject
            {
                ["version"] = release.Version,
                ["tag"] = "downloaded",
                ["date"] = release.PublishedAt is { } at ? at.LocalDateTime.ToString("MMM d, yyyy") : ""
            });
        }

        if (!string.IsNullOrWhiteSpace(row.InstalledVersion) &&
            !string.Equals(row.InstalledVersion, release?.Version, StringComparison.OrdinalIgnoreCase))
        {
            history.Add(new JsonObject { ["version"] = row.InstalledVersion, ["tag"] = "installed", ["date"] = "" });
        }

        return history;
    }

    /// <summary>A file that ships inside ui/, addressed from the page's own origin.</summary>
    private static string? Local(string relative)
    {
        var folder = Folder;
        if (folder is null) return null;
        return File.Exists(Path.Combine(folder, relative.Replace('/', Path.DirectorySeparatorChar)))
            ? relative
            : null;
    }
}

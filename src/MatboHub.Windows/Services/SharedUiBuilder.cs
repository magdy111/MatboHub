using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using MatboHub.Models;
using Windows.Storage.Pickers;

namespace MatboHub.Services;

/// <summary>
/// The Builder half of the bridge. Contract: mac/BUILDER-BRIDGE.md - the same commands and the
/// same answers, so ui/js/pages/builder.js is the only Builder either shell draws. Everything here
/// is the work the XAML Builder page already did, moved behind the bridge instead of rewritten:
/// BuildManifest reads a folder, BuildStore keeps the list, BuildRunner does the build and the
/// machine lock decides whether any of it is offered at all.
/// </summary>
public static partial class SharedUi
{
    private static readonly object BuilderSync = new();
    private static BuildRunner? _builderRunner;
    private static CancellationTokenSource? _builderCancel;

    /// <summary>Every builder: method the page can send, answered in one place.</summary>
    private static async Task<JsonNode?> BuilderAsync(string method, JsonObject p)
    {
        var unlocked = BuilderGate.IsUnlocked();
        if (!unlocked && method != "builder:state")
            throw new InvalidOperationException("The Builder is locked on this machine.");

        switch (method)
        {
            case "builder:state":
            {
                var sdk = await Task.Run(DotnetSdk.Version);
                return BuilderState(unlocked, sdk);
            }

            case "builder:choose":
                return new JsonObject { ["path"] = await BuilderChooseAsync(p["kind"]?.GetValue<string>() ?? "folder") };

            case "builder:add":
                return new JsonObject { ["row"] = await BuilderAddAsync(p) };

            case "builder:build":
                BuilderStart(p["id"]?.GetValue<string>() ?? "");
                return JsonValue.Create(true);

            case "builder:cancel":
            {
                lock (BuilderSync) _builderCancel?.Cancel();
                Log.Info("Builder: the page asked the build to stop");
                return JsonValue.Create(true);
            }

            case "builder:remove":
            {
                var id = p["id"]?.GetValue<string>() ?? "";
                if (string.IsNullOrEmpty(id)) throw new InvalidOperationException("No project was named.");
                BuildStore.Remove(id);
                Log.Info($"Builder: removed {id} from the list");
                return JsonValue.Create(true);
            }

            case "builder:openLog":
                return JsonValue.Create(BuilderOpenLog(p["id"]?.GetValue<string>() ?? ""));

            case "builder:installTools":
                BuilderInstallTools();
                return JsonValue.Create(true);
        }

        throw new InvalidOperationException($"unknown method {method}");
    }

    /// <summary>
    /// The whole page in one answer: whether the row exists, what can build, what did, and the
    /// five step names this machine reports. The page draws the names it is given, so Windows
    /// says "Restore" where the Mac says "Resolve" and neither page has to know the difference.
    /// </summary>
    private static JsonObject BuilderState(bool unlocked, string sdk)
    {
        var running = BuildLock.IsBusy ? BuildLock.CurrentId : "";
        var failure = BuildStore.LastFailure();
        var built = LocalCatalog.All();

        var rows = new JsonArray();
        foreach (var project in BuildStore.Projects())
        {
            var local = built.FirstOrDefault(a => string.Equals(a.Id, project.Id, StringComparison.OrdinalIgnoreCase));
            var failed = failure is not null && string.Equals(failure.ProjectId, project.Id, StringComparison.OrdinalIgnoreCase);

            var row = new JsonObject
            {
                ["id"] = project.Id,
                ["name"] = project.Name,
                ["version"] = local?.Version ?? project.Version ?? "",
                ["detail"] = DetailFor(project),
                ["status"] = failed ? "failed" : local is not null ? "built" : "never",
                ["running"] = string.Equals(running, project.Id, StringComparison.OrdinalIgnoreCase),
                ["logPath"] = BuilderLogPath(project.Id, local, failure)
            };

            if (failed)
            {
                row["message"] = failure!.Message;
                row["builtAtISO"] = failure.At;
            }
            else if (local is not null)
            {
                row["builtAtISO"] = local.BuiltAt;
                row["duration"] = local.Duration ?? "";
            }

            rows.Add(row);
        }

        var steps = new JsonArray();
        foreach (var name in BuildRunner.StepNames) steps.Add(name);

        return new JsonObject
        {
            ["unlocked"] = unlocked,
            ["toolchain"] = new JsonObject
            {
                ["found"] = !string.IsNullOrEmpty(sdk),
                ["version"] = string.IsNullOrEmpty(sdk) ? "" : $".NET SDK {sdk}",
                ["path"] = DotnetSdk.Exe
            },
            ["projects"] = rows,
            ["running"] = running,
            ["steps"] = steps,
            ["root"] = BuildStore.Root,
            ["logs"] = Path.Combine(Log.DataDirectory, "builds"),
            ["installRoot"] = InstallService.InstallRoot
        };
    }

    /// <summary>The folder, what it targets, and how it said so. The same line the XAML page drew.</summary>
    private static string DetailFor(BuildProject project)
    {
        var parts = new List<string> { project.Folder };
        if (!string.IsNullOrEmpty(project.Framework)) parts.Add($".NET {project.Framework}");
        parts.Add(project.UsedDotNetDefault ? "no manifest" : BuildManifest.FileName);
        return string.Join(" \u00B7 ", parts);
    }

    /// <summary>
    /// The page cannot open a picker, so the shell does. A cancelled picker answers with an empty
    /// path rather than an error: closing a picker is not something to report as a failure.
    /// </summary>
    private static async Task<string> BuilderChooseAsync(string kind)
    {
        if (_window is null) return "";

        if (string.Equals(kind, "zip", StringComparison.OrdinalIgnoreCase))
        {
            var file = new FileOpenPicker();
            file.FileTypeFilter.Add(".zip");
            WinRT.Interop.InitializeWithWindow.Initialize(file, WinRT.Interop.WindowNative.GetWindowHandle(_window));
            var picked = await file.PickSingleFileAsync();
            return picked?.Path ?? "";
        }

        var folder = new FolderPicker();
        folder.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(folder, WinRT.Interop.WindowNative.GetWindowHandle(_window));
        var chosen = await folder.PickSingleFolderAsync();
        return chosen?.Path ?? "";
    }

    /// <summary>
    /// Adds what the person picked. A zip is unpacked into the Builder's own staging folder first,
    /// which is why it waits for a running build the same way the XAML page did.
    /// </summary>
    private static async Task<JsonObject> BuilderAddAsync(JsonObject p)
    {
        var kind = p["kind"]?.GetValue<string>() ?? "folder";
        var path = p["path"]?.GetValue<string>() ?? "";
        if (string.IsNullOrWhiteSpace(path)) throw new InvalidOperationException("Nothing was picked.");

        if (string.Equals(kind, "zip", StringComparison.OrdinalIgnoreCase))
        {
            if (BuildLock.IsBusy)
                throw new InvalidOperationException("A build is running. A zip is unpacked into the Builder's own folder, so add it when the build has finished.");
            path = await BuilderUnpackAsync(path);
        }

        var (project, error) = await Task.Run(() => BuildManifest.Read(path));
        if (project is null)
            throw new InvalidOperationException(string.IsNullOrEmpty(error) ? "That folder cannot be built" : error);

        BuildStore.AddOrUpdate(project);
        Log.Info($"Builder: added {project.Id} from {path}");

        return new JsonObject
        {
            ["id"] = project.Id,
            ["name"] = project.Name,
            ["version"] = project.Version ?? "",
            ["detail"] = DetailFor(project),
            ["status"] = "never",
            ["running"] = false
        };
    }

    private static async Task<string> BuilderUnpackAsync(string zipPath)
    {
        var name = Path.GetFileNameWithoutExtension(zipPath);
        var target = Path.Combine(Log.DataDirectory, "builds", "_staging", name);

        await Task.Run(() =>
        {
            if (Directory.Exists(target)) Directory.Delete(target, true);
            Directory.CreateDirectory(target);
            ZipFile.ExtractToDirectory(zipPath, target);
        });

        // A zip of one folder is the usual shape: step into it so the manifest is where the
        // reader looks for it.
        var folders = Directory.GetDirectories(target);
        var files = Directory.GetFiles(target);
        return folders.Length == 1 && files.Length == 0 ? folders[0] : target;
    }

    /// <summary>
    /// Starts a build and answers at once. Everything after that is events, the same shape the Mac
    /// sends, so a build that takes ten minutes does not hold a request open for ten minutes.
    /// </summary>
    private static void BuilderStart(string id)
    {
        if (string.IsNullOrEmpty(id)) throw new InvalidOperationException("No project was named.");

        lock (BuilderSync)
        {
            if (_builderRunner is not null)
                throw new InvalidOperationException("A build is already running. One build runs at a time.");
        }

        if (BuildLock.IsBusy)
            throw new InvalidOperationException("A build is already running. One build runs at a time.");

        var project = BuildStore.Projects()
                          .FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase))
                      ?? throw new InvalidOperationException($"No project called {id}");

        var cts = new CancellationTokenSource();
        var runner = new BuildRunner(project);

        runner.StepChanged += (index, state) => PostAny(new JsonObject
        {
            ["event"] = "builder:step",
            ["data"] = new JsonObject
            {
                ["id"] = project.Id,
                ["step"] = index,
                ["name"] = index >= 0 && index < BuildRunner.StepNames.Length ? BuildRunner.StepNames[index] : "",
                ["state"] = StepName(state)
            }
        });

        runner.LineAdded += (time, text) => PostAny(new JsonObject
        {
            ["event"] = "builder:line",
            ["data"] = new JsonObject { ["id"] = project.Id, ["time"] = time, ["text"] = text }
        });

        runner.CountsChanged += (warnings, errors) => PostAny(new JsonObject
        {
            ["event"] = "builder:counts",
            ["data"] = new JsonObject { ["id"] = project.Id, ["warnings"] = warnings, ["errors"] = errors }
        });

        lock (BuilderSync)
        {
            _builderRunner = runner;
            _builderCancel = cts;
        }

        Log.Info($"Builder: building {project.Id} from the shared page");

        _ = Task.Run(async () =>
        {
            BuildResult result;
            try
            {
                result = await runner.RunAsync(cts.Token);
            }
            catch (Exception ex)
            {
                Log.Error("Builder: the run stopped unexpectedly", ex);
                result = new BuildResult { Ok = false, Message = $"The build stopped unexpectedly: {ex.Message}" };
            }

            lock (BuilderSync)
            {
                _builderRunner = null;
                _builderCancel = null;
            }
            cts.Dispose();

            PostAny(new JsonObject
            {
                ["event"] = "builder:done",
                ["data"] = new JsonObject
                {
                    ["id"] = project.Id,
                    ["ok"] = result.Ok,
                    ["cancelled"] = result.Cancelled,
                    ["version"] = result.Version ?? "",
                    ["message"] = result.Message ?? "",
                    ["failedStep"] = result.FailedStep ?? "",
                    ["duration"] = BuildRunner.FormatDuration(result.Elapsed),
                    ["logPath"] = result.LogPath ?? ""
                }
            });
        });
    }

    private static string StepName(BuildStepState state) => state switch
    {
        BuildStepState.Waiting => "waiting",
        BuildStepState.Running => "running",
        BuildStepState.Done => "done",
        BuildStepState.Failed => "failed",
        BuildStepState.Skipped => "skipped",
        _ => "waiting"
    };

    /// <summary>Where this project's log is, or "" when it has never been built here.</summary>
    private static string BuilderLogPath(string id, LocalApp? local, BuildFailure? failure)
    {
        if (failure is not null && string.Equals(failure.ProjectId, id, StringComparison.OrdinalIgnoreCase)
                                && !string.IsNullOrEmpty(failure.LogPath))
            return failure.LogPath;

        if (local is null) return "";
        var path = BuildStore.LogPathFor(local.Id, local.Version);
        return File.Exists(path) ? path : "";
    }

    private static bool BuilderOpenLog(string id)
    {
        if (string.IsNullOrEmpty(id)) throw new InvalidOperationException("No project was named.");

        var local = LocalCatalog.All().FirstOrDefault(a => string.Equals(a.Id, id, StringComparison.OrdinalIgnoreCase));
        var path = BuilderLogPath(id, local, BuildStore.LastFailure());
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
            throw new InvalidOperationException("There is no log for this project yet");

        Log.Info($"Builder: opening the log for {id} ({path})");
        Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
        return true;
    }

    /// <summary>
    /// Brings in the .NET SDK, the one toolchain this machine can be missing. It reports the same
    /// way a build does, with an empty id, so the page shows the line without inventing a project.
    /// </summary>
    private static void BuilderInstallTools()
    {
        _ = Task.Run(async () =>
        {
            void Say(string line)
            {
                Log.Info($"Builder: {line}");
                PostAny(new JsonObject
                {
                    ["event"] = "builder:install",
                    ["data"] = new JsonObject { ["id"] = "", ["percent"] = 0, ["stage"] = line }
                });
            }

            var ok = await DotnetSdk.EnsureAsync(Say);
            PostAny(new JsonObject
            {
                ["event"] = "builder:done",
                ["data"] = new JsonObject
                {
                    ["id"] = "",
                    ["ok"] = ok,
                    ["message"] = ok ? "" : "The build tools could not be installed"
                }
            });
        });
    }

    /// <summary>
    /// Posts from a build thread. WebView2 only takes a message on the thread that owns it, and a
    /// build reports from a worker, so every builder event goes through the window's queue.
    /// </summary>
    private static void PostAny(JsonObject message)
    {
        var window = _window;
        if (window is null)
        {
            Post(message);
            return;
        }

        if (window.DispatcherQueue.HasThreadAccess) Post(message);
        else window.DispatcherQueue.TryEnqueue(() => Post(message));
    }
}

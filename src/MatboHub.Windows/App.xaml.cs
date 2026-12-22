using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MatboHub.Services;
using Microsoft.UI.Xaml;

namespace MatboHub;

public partial class App : Application
{
    private static bool _shuttingDown;

    /// <summary>
    /// True once something really means to end the Hub - the tray's Exit, an update hand-off,
    /// or a shutdown. Until then closing the window only hides it.
    /// </summary>
    public static bool Quitting
    {
        get => _shuttingDown;
        set => _shuttingDown = value;
    }
    private static Mutex? _instanceMutex;

    public static MainWindow? Main { get; private set; }

    /// <summary>The app whose page is open, so a language switch keeps you on it.</summary>
    public static string? LastDetailId { get; set; }
    public static TrayIcon? Tray { get; private set; }
    public static UpdateService Updates { get; } = new();

    /// <summary>The last thing a transfer told the tray, so a quiet transfer touches nothing.</summary>
    private static string _lastTransferNote = "";

    /// <summary>
    /// The icon's words: what is in flight when something is, otherwise what the last check
    /// found. A download says how far it has got, because that is the question a person asks
    /// of an icon that is doing something.
    /// </summary>
    private static string TrayTooltip()
    {
        if (TransferService.Current is { Running: true } state)
        {
            // The Hub updating itself would otherwise read "MatboHub - MatboHub 0.1.41".
            var name = string.IsNullOrWhiteSpace(state.Version)
                ? state.AppName
                : string.Equals(state.AppName, "MatboHub", StringComparison.OrdinalIgnoreCase)
                    ? state.Version
                    : $"{state.AppName} {state.Version}";

            return state.Stage == TransferStage.Downloading && state.Total > 0
                ? $"MatboHub - {name} {(int)Math.Round(state.Fraction * 100)}%"
                : $"MatboHub - {TransferWords.Title(state)}";
        }

        if (Updates.IsOffline)
        {
            return Updates.LastGoodCheck is { } when
                ? $"MatboHub - offline, last check {when:HH:mm}"
                : "MatboHub - offline";
        }

        return Updates.UpdateCount > 0
            ? $"MatboHub - {Updates.UpdateCount} update(s) available"
            : $"MatboHub - {Updates.StatusText}";
    }

    public App()
    {
        ApplyStateOverride(Environment.GetCommandLineArgs());
        // Before the first log line: opening the log creates the new data folder, and the move
        // from the old one only runs when that folder is absent.
        Legacy.MigrateData();
        // The rename of the file copier from Transfer to Teleport is not in this build: the app
        // it renames has not shipped under its new name yet, and moving the install record to an
        // id no release carries would leave the Hub listing an installed app as not installed.
        // Legacy.MigrateRenamedApp() ships with that app's own release, and is tested either way.
        Log.Info("App: constructor, loading application resources");
        try
        {
            InitializeComponent();
            Log.Info("App: application resources loaded");
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(ex);
            Log.Fatal("The application resources could not be loaded", ex, reportKind: "startup");
            Environment.Exit(1);
            return;
        }

        UnhandledException += (_, e) =>
        {
            Log.Fatal("An unhandled exception stopped MatboHub", e.Exception);
            e.Handled = true;
            Environment.Exit(1);
        };

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Log.Fatal("An unhandled exception stopped MatboHub", e.ExceptionObject as Exception);

        // A task nobody awaited that threw used to vanish without a line anywhere. It is still
        // not fatal, but it is written down: a failure with no trace is the one nobody can fix.
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Error("A background task failed with nobody waiting for it", e.Exception);
            e.SetObserved();
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            if (TryRunHelperModes())
            {
                return;
            }

            if (TryRunElevatedInstall())
            {
                return;
            }

            if (TryRunElevatedUninstall())
            {
                return;
            }

            if (TryRunRemove())
            {
                return;
            }

            Localization.Load();

            LogStartupInfo();

            // Before the single-instance wait, not after: the copy that started this one is
            // holding the mutex and waiting for this line. Confirming later would leave both
            // copies waiting on each other and roll back a perfectly good update.
            PendingMarker.Confirm(PendingMarker.HubId, InstallService.RunningVersion(PendingMarker.HubId));
            PendingMarker.ClearStale(DateTimeOffset.Now);

            if (!TakeSingleInstance())
            {
                // A second launch is someone asking for the Hub, not a request for a second Hub:
                // the copy that owns the lock brings its window forward, and this one leaves.
                Log.Info("OnLaunched: another copy of the Hub is already running, this one exits");
                if (!args.Arguments.Contains("--tray", StringComparison.OrdinalIgnoreCase))
                {
                    SingleInstance.Raise();
                }
                Environment.Exit(0);
                return;
            }

            // The copy that owns the lock is the one that can answer a second launch.
            var ui = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
            SingleInstance.Listen(() =>
            {
                if (ui is null) return;
                ui.TryEnqueue(ShowMainWindow);
            });

            // The safe-start marker goes down before any window exists. A start that dies before
            // its first frame leaves it behind, and the next start reads it and draws that run on
            // the CPU - without touching a single setting.
            Stage.Begin("startup.safe-start");
            SafeStart.Begin(typeof(App).Assembly.GetName().Version?.ToString() ?? "");
            Stage.End("startup.safe-start");

            // One thread, once a second, asking whether the Hub has been on the same step too long.
            HangWatch.Start();

            // The Action Center, for the one line that says an update is in.
            Notify.Register();

            InstallService.AdoptIfInstallerCopy("matbo-hub");
            // Files are per machine, the installed list per user: record what another user installed.
            foreach (var known in Models.AppRegistry.All)
            {
                if (!string.Equals(known.Id, "matbo-hub", StringComparison.OrdinalIgnoreCase)) InstallService.AdoptFromDisk(known.Id);
            }

            // The Start menu entry is repaired by the helper, not here. It is the same exe in the
            // same install folder running as the same user, so it can write the per-user entry,
            // and it is not a XAML window in the middle of starting: touching the shell from here
            // is what killed the Hub every time it started from its install folder.

            // The same for the Settings > Apps entries: every installed app is rewritten to
            // point at the exe that exists now, and an entry whose app was deleted by hand is
            // taken away instead of sitting there dead.
            _ = Task.Run(() => InstalledAppsService.Sync());

            // Best effort, on a background thread: old version folders and leftover
            // downloads. Failing here changes nothing about the start.
            _ = Task.Run(() => Housekeeping.Run("matbo-hub"));

            // The Premiere panel: written into the folder Premiere loads from, handed the open
            // project's scenes and thumbnails, and put back when a Premiere update dropped it.
            // Adobe's own plugin cache is never touched. Nobody is asked anything, and a
            // failure is only a log line.
            _ = Task.Run(() => PanelInstall.Ensure());

            // The Resolve panel: the same pass against Resolve's own plugin folder. That folder
            // is shared by every user on the machine, so a machine where it is not writable is
            // left alone and says so instead of asking for a permission the user did not.
            _ = Task.Run(() => ResolvePanelInstall.Ensure());

            // A report kept because the machine was offline goes now, once, in the background.
            _ = Task.Run(() => AutoReport.FlushAsync());

            // Before the window: the rows are on disk and in the compiled-in list, so the first
            // frame has the apps on it instead of an empty page waiting for a check to answer.
            Updates.Start();
            Log.Info("OnLaunched: rows primed before the window");

            // Started by Windows at sign-in: no window at all until he opens one from the tray.
            // A manual launch, which is every other start, opens the window as always.
            // Once per version, and after any failed start: tests the kinds of XAML the window uses one
            // by one in a fresh process and logs which one is refused. Skipped on every other start.
            if (StartupDiagnostics.ShouldProbe()) StartupDiagnostics.Probe("fresh process, before the window");

            var startHidden = args.Arguments.Contains("--tray", StringComparison.OrdinalIgnoreCase);

            if (startHidden)
            {
                // Nothing is in front of him, so an automatic update may take the machine.
                AutoUpdate.NoteWindow(false);
                Log.Info("OnLaunched: started with Windows, staying in the tray with no window");
            }
            else
            {
                Log.Info("OnLaunched: creating the window");
                Stage.Begin("startup.window");
                Main = new MainWindow();
                Stage.End("startup.window");
                Log.Info("OnLaunched: window created");

                Stage.Begin("startup.activate");
                Main.Activate();
                Stage.End("startup.activate");
                Log.Info("OnLaunched: window activated");
                StartupDiagnostics.ClearFailed();

                // The motion gate asks about this window, and the taskbar button is the one that
                // shows a download while the Hub is behind something else.
                var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(Main);
                MotionGate.Start(hwnd);
                TaskbarProgress.Attach(hwnd);
            }

            // An entry that survived an update must name the build that is running now.
            _ = Task.Run(() => StartupService.Repair());

            Log.Info("OnLaunched: creating the tray icon");
            Tray = new TrayIcon();
            Tray.OpenRequested += (_, _) => ShowMainWindow();
            Tray.CheckRequested += async (_, _) => await Updates.CheckAsync(force: true);
            Tray.ExitRequested += (_, _) => Shutdown();
            Tray.Show("MatboHub - Windows apps");
            Log.Info("OnLaunched: tray icon done");

            // CI's eyes: render the pages to PNGs and exit. Nothing else about the app changes,
            // and a normal start never takes this path.
            if (CaptureMode.FolderFrom(Environment.GetCommandLineArgs()) is { } captureFolder)
            {
                Log.Info("OnLaunched: capture mode, the window is being rendered for CI");
                if (Main is { } captureWindow) _ = CaptureMode.RunAsync(captureWindow, captureFolder);
            }

            Updates.StateChanged += (_, _) =>
            {
                Tray?.SetTooltip(TrayTooltip());
                Tray?.SetUpdateAvailable(Updates.UpdateCount > 0);
            };

            // A transfer in flight reaches the tray too. The window can be closed to the tray
            // while the Hub updates itself, and then the icon's own words are the only sign
            // that anything is happening. Only a change of words touches the icon.
            TransferService.Changed += () =>
            {
                var note = TransferService.Current is { Running: true } live
                    ? $"{TransferWords.Title(live)} {(int)Math.Round(live.Fraction * 100)}"
                    : "";
                if (note == _lastTransferNote) return;
                _lastTransferNote = note;

                Main?.DispatcherQueue?.TryEnqueue(() => Tray?.SetTooltip(TrayTooltip()));

                // The same fact on the window's own button, so a Hub behind another window still
                // shows how far its download has got.
                var transfer = TransferService.Current;
                if (transfer is { Running: true })
                {
                    TaskbarProgress.Set(transfer.Fraction,
                        transfer.Stage == TransferStage.Failed ? TaskbarState.Error : TaskbarState.Normal);
                }
                else
                {
                    TaskbarProgress.Clear();
                }
            };

            Log.Info("OnLaunched: done");
        }
        catch (Exception ex)
        {
            // The full picture first (exception chain, HRESULT, loaded WinUI files, app folder),
            // then the short line and the message box as before.
            StartupDiagnostics.Write(ex);
            StartupDiagnostics.MarkFailed();
            StartupDiagnostics.Probe("in the process that failed");
            Log.Fatal("MatboHub could not start", ex, reportKind: "startup");
            Environment.Exit(1);
        }
    }


    /// <summary>
    /// One Hub per user session. A copy started by the update hand-off waits for the old one
    /// to let go, so the two never overlap and no second window or stray tray icon appears.
    /// If the lock cannot be taken at all, the app starts anyway rather than refusing to run.
    /// </summary>
    private static bool TakeSingleInstance()
    {
        try
        {
            _instanceMutex = new Mutex(false, @"Local\MatboHub.SingleInstance");
            var wait = HasRelaunchFlag() ? TimeSpan.FromSeconds(30) : TimeSpan.Zero;

            try
            {
                if (_instanceMutex.WaitOne(wait))
                {
                    Log.Info("Single instance: this copy owns the Hub");
                    return true;
                }
            }
            catch (AbandonedMutexException)
            {
                Log.Info("Single instance: the previous copy did not let go cleanly, taking over");
                return true;
            }

            return false;
        }
        catch (Exception ex)
        {
            Log.Warn($"Single instance: the check failed, starting anyway ({ex.Message})");
            return true;
        }
    }

    private static bool HasRelaunchFlag()
    {
        var args = Environment.GetCommandLineArgs();
        return Array.Exists(args, a => a.Equals("--relaunch", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Hands the restart to a detached step and steps aside. This process cannot do the swap
    /// itself: its own exe is the one being replaced, and the new build has to start after
    /// this one is gone, not before it.
    /// </summary>
    /// <summary>No window yet (a start with Windows) or a window hidden in the tray: nothing is on screen.</summary>
    private static bool IsInTray()
    {
        try
        {
            return Main is null || !Main.AppWindow.IsVisible;
        }
        catch (Exception ex)
        {
            Log.Warn($"Update: the window state could not be read ({ex.Message})");
            return false;
        }
    }

    public static bool StartUpdateHandoff(string id, string newExe, string newVersion, string previousVersion, bool quiet = false)
    {
        if (string.IsNullOrEmpty(newExe) || !File.Exists(newExe))
        {
            Log.Warn($"Update: there is no exe at '{newExe}'");
            return false;
        }

        // An update that installed itself must never put its window in front of someone who is
        // working: it comes back to the tray, and the notification is what says it is there.
        var inTray = quiet || IsInTray();
        Log.Info($"Update: the Hub is {(inTray ? "in the tray, the new copy will stay there" : "on screen, the new copy opens its window")}");

        // Written before the launcher starts, so the new build clearing it is proof it came up.
        PendingMarker.Write(id, newVersion, previousVersion);
        ShortcutService.PointAt(newExe);

        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = newExe,
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(newExe) ?? ""
            };

            // ArgumentList quotes each value itself, so a path with spaces is safe.
            startInfo.ArgumentList.Add("--update-launch");
            startInfo.ArgumentList.Add(Environment.ProcessId.ToString());
            startInfo.ArgumentList.Add(newExe);
            startInfo.ArgumentList.Add(id);
            startInfo.ArgumentList.Add(newVersion);
            startInfo.ArgumentList.Add(previousVersion);

            // Whether the Hub was out of sight when the update began, read before anything hides it.
            // The new copy is started with --tray in that case and opens no window.
            if (inTray) startInfo.ArgumentList.Add("--tray");

            var launcher = Process.Start(startInfo);
            if (launcher is null)
            {
                Log.Warn("Update: the launcher did not start");
                return false;
            }

            Log.Info($"Update: launcher {launcher.Id} is waiting for this copy to exit");
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn($"Update: the launcher could not start ({ex.Message})");
            return false;
        }
    }

    /// <summary>
    /// The elevated install instance is told which folder to keep its state in, so the record
    /// lands in the profile of the person who started the install even when Windows runs the
    /// elevated process under another administrator account.
    /// </summary>
    private static void ApplyStateOverride(string[] args)
    {
        var install = Array.FindIndex(args, x => x.Equals("--install", StringComparison.OrdinalIgnoreCase));
        if (install < 0)
        {
            install = Array.FindIndex(args, x => x.Equals("--uninstall", StringComparison.OrdinalIgnoreCase));
        }

        if (install < 0) return;

        var state = Array.FindIndex(args, x => x.Equals("--state", StringComparison.OrdinalIgnoreCase));
        if (state < 0 || args.Length < state + 2) return;

        var folder = args[state + 1];
        if (!string.IsNullOrWhiteSpace(folder))
        {
            Log.DataDirectoryOverride = folder;
        }
    }

    /// <summary>
    /// The elevated instance of this same exe starts with "--install id version zip sha256",
    /// does the work with no window, writes a small result file, and exits. Nothing else
    /// in the app runs in that mode.
    /// </summary>
    /// <summary>
    /// Two ways of running with no window at all: as the elevated helper, and as the one-time
    /// registration the setup exe calls so the first update never shows a prompt.
    /// </summary>
    private static bool TryRunHelperModes()
    {
        var args = Environment.GetCommandLineArgs();

        var launchIndex = Array.FindIndex(args, a => a.Equals("--update-launch", StringComparison.OrdinalIgnoreCase));
        if (launchIndex >= 0 && args.Length >= launchIndex + 6)
        {
            _ = int.TryParse(args[launchIndex + 1], out var oldPid);
            var code = UpdateLauncher.Run(
                oldPid,
                args[launchIndex + 2],
                args[launchIndex + 3],
                args[launchIndex + 4],
                args[launchIndex + 5],
                Array.Exists(args, a => a.Equals("--tray", StringComparison.OrdinalIgnoreCase)));

            Environment.Exit(code);
            return true;
        }

        // The elevated copy of the Resolve panel install, started by the button in the app after
        // Windows' one permission prompt. It does its pass, opens the panel's data folder so the
        // Hub can keep the library current, writes what it did for the window that asked, and
        // exits: nothing of this process stays behind.
        var panelIndex = Array.FindIndex(args, a => a.Equals("--panel-resolve-install", StringComparison.OrdinalIgnoreCase));
        if (panelIndex >= 0)
        {
            var stateIndex = Array.FindIndex(args, a => a.Equals("--state", StringComparison.OrdinalIgnoreCase));
            var stateDir = stateIndex >= 0 && args.Length > stateIndex + 1 ? args[stateIndex + 1] : "";
            var code = ResolvePanelInstall.RunElevated(stateDir);
            Environment.Exit(code);
            return true;
        }

        if (args.Any(a => a.Equals("--helper-serve", StringComparison.OrdinalIgnoreCase)))
        {
            Log.Info("Helper: running as the elevated helper");
            var code = HelperServer.Run(idleMinutes: 360);
            Environment.Exit(code);
            return true;
        }

        if (args.Any(a => a.Equals("--helper-register", StringComparison.OrdinalIgnoreCase)))
        {
            var exe = Environment.ProcessPath ?? "";
            var ok = HelperTask.Replace(exe, out var message);
            Log.Info($"Helper register: ok={ok} {message}");

            if (ok)
            {
                HelperTask.Start(out var started);
                Log.Info($"Helper register: start {started}");
            }

            Environment.Exit(ok ? 0 : 1);
            return true;
        }

        return false;
    }

    private static bool TryRunElevatedInstall()
    {
        var args = Environment.GetCommandLineArgs();
        var index = Array.FindIndex(args, a => a.Equals("--install", StringComparison.OrdinalIgnoreCase));
        if (index < 0) return false;

        if (args.Length < index + 5)
        {
            Log.Error("Elevated install: not enough arguments");
            Environment.Exit(2);
            return true;
        }

        var id = args[index + 1];
        var version = args[index + 2];
        var zipPath = args[index + 3];
        var sha256 = args[index + 4];

        Log.Info($"Elevated install: {id} {version} from {zipPath}");
        InstallResult result;
        try
        {
            result = InstallService.ExecuteElevated(id, version, zipPath, sha256);
        }
        catch (Exception ex)
        {
            Log.Fatal("Elevated install failed", ex, showBox: false);
            result = new InstallResult { Message = ex.Message };
        }

        InstallService.WriteResultFile(result);
        Log.Info($"Elevated install finished: ok={result.Ok} {result.Message}");

        // This copy is already elevated, so registering the helper here costs nothing and
        // means the update after this one does not ask for permission at all.
        if (result.Ok && string.Equals(id, "matbo-hub", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrEmpty(result.ExePath))
        {
            var registered = HelperTask.Replace(result.ExePath, out var message);
            Log.Info($"Elevated install: helper registration ok={registered} {message}");

            if (registered)
            {
                HelperTask.Start(out var started);
                Log.Info($"Elevated install: helper start {started}");
            }
        }

        Environment.Exit(result.Ok ? 0 : 1);
        return true;
    }

    /// <summary>
    /// The elevated half of a removal: "--uninstall id --state folder", no window, one answer
    /// in the same result file the elevated install uses, then exit. The folder it deletes is
    /// rebuilt from the id inside HelperServer, so no path is ever taken from here.
    /// </summary>
    private static bool TryRunElevatedUninstall()
    {
        var args = Environment.GetCommandLineArgs();
        var index = Array.FindIndex(args, a => a.Equals("--uninstall", StringComparison.OrdinalIgnoreCase));
        if (index < 0) return false;

        Localization.Load();

        if (args.Length < index + 2)
        {
            Log.Error("Elevated uninstall: no app id was given");
            Environment.Exit(2);
            return true;
        }

        var id = args[index + 1];
        Log.Info($"Elevated uninstall: {id}");

        HelperReply reply;
        try
        {
            reply = HelperServer.RemoveApp(id);
        }
        catch (Exception ex)
        {
            Log.Fatal("The elevated removal failed", ex, showBox: false);
            reply = new HelperReply { Ok = false, Message = ex.Message };
        }

        InstallService.WriteResultFile(new InstallResult
        {
            Ok = reply.Ok,
            Message = reply.Message,
            Folder = reply.Folder
        });

        Log.Info($"Elevated uninstall finished: ok={reply.Ok} {reply.Message}");
        Environment.Exit(reply.Ok ? 0 : 1);
        return true;
    }

    /// <summary>
    /// What Settings > Apps > Uninstall runs: "--remove id --state folder". There is no window
    /// to host a dialog, so the question is a plain message box, and the work itself is the same
    /// UninstallService the Hub's own Remove button uses.
    /// </summary>
    private static bool TryRunRemove()
    {
        var args = Environment.GetCommandLineArgs();
        var index = Array.FindIndex(args, a => a.Equals("--remove", StringComparison.OrdinalIgnoreCase));
        if (index < 0) return false;

        if (args.Length < index + 2)
        {
            NativeMessageBox.ShowError(Localization.T("native.remove.noname"));
            Environment.Exit(2);
            return true;
        }

        var id = args[index + 1];
        var name = InstalledAppsService.DisplayName(id);

        Log.Info($"Remove: asked to remove {id}");

        if (!NativeMessageBox.Confirm(
                string.Format(Localization.T("native.remove.confirm"), name),
                string.Format(Localization.T("native.remove.title"), name)))
        {
            Log.Info($"Remove: {id} was not confirmed");
            Environment.Exit(0);
            return true;
        }

        InstallResult result;
        try
        {
            result = UninstallService.RemoveApp(id, removeDataFolder: false);
        }
        catch (Exception ex)
        {
            Log.Fatal($"Remove: {id} failed", ex, showBox: false);
            result = new InstallResult { Message = ex.Message };
        }

        if (result.Ok) NativeMessageBox.ShowInfo(string.Format(Localization.T("native.remove.done"), name));
        else if (!result.Cancelled) NativeMessageBox.ShowError(string.Format(Localization.T("native.remove.failed"), name, result.Message));

        Environment.Exit(result.Ok ? 0 : 1);
        return true;
    }

    private static void LogStartupInfo()
    {
        // The version used to be typed in here, and it said 0.1.19.1 in every build after it.
        // A log that names the wrong build sends whoever reads it after a stale folder that is
        // not there, so this now reads the assembly, the exe on disk and the folder it runs from.
        var assembly = typeof(App).Assembly.GetName().Version?.ToString() ?? "unknown";
        var exe = Environment.ProcessPath ?? "";
        var fileVersion = "";
        try
        {
            if (File.Exists(exe)) fileVersion = System.Diagnostics.FileVersionInfo.GetVersionInfo(exe).FileVersion ?? "";
        }
        catch (Exception ex)
        {
            Log.Warn($"Startup: the exe version could not be read ({ex.Message})");
        }

        Log.Info($"MatboHub {assembly} starting (exe {exe}, file version {fileVersion}, " +
                 $"current install {InstallService.RunningVersion("matbo-hub")})");
        Log.Info($"OS: {Environment.OSVersion} (64-bit process: {Environment.Is64BitProcess})");
        Log.Info($".NET: {Environment.Version}");
        Log.Info($"App folder: {AppContext.BaseDirectory}");

        foreach (var name in new[] { "Microsoft.WindowsAppRuntime.dll", "Microsoft.ui.xaml.dll", "MatboHub.dll", "resources.pri" })
        {
            var path = Path.Combine(AppContext.BaseDirectory, name);
            Log.Info($"{name}: {(File.Exists(path) ? "present" : "MISSING")}");
        }
    }

    public static void ShowMainWindow()
    {
        try
        {
            // A start with Windows has no window yet. The first Open from the tray builds it,
            // which is why the window is not created at sign-in and nothing flashes on screen.
            if (Main is null)
            {
                Log.Info("Window: first open from the tray, building the window now");
                Main = new MainWindow();
            }

            Main.ShowFromTray();
        }
        catch (Exception ex)
        {
            Log.Fatal("The window could not be opened from the tray", ex);
        }
    }

    public static void Shutdown()
    {
        if (_shuttingDown) return;
        _shuttingDown = true;

        Log.Info("MatboHub shutting down");
        SingleInstance.Stop();
        try
        {
            _instanceMutex?.ReleaseMutex();
        }
        catch (Exception)
        {
            // not owned here, nothing to release
        }

        try
        {
            Updates.Stop();
            Tray?.Dispose();
            Tray = null;
        }
        catch (Exception ex)
        {
            Log.Error("Cleanup during shutdown failed", ex);
        }

        try
        {
            Current?.Exit();
        }
        catch (Exception ex)
        {
            Log.Error("Application.Exit failed", ex);
        }

        // The UI loop can keep a hidden window alive after Exit(); a tray app must really go.
        Environment.Exit(0);
    }
}

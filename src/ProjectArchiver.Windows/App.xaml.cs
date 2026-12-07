using Microsoft.UI.Xaml;
using ProjectArchiver.Core;
using ProjectArchiver.Services;

namespace ProjectArchiver;

public partial class App : Application
{
    private static Mutex? _single;

    /// <summary>True once Exit has been chosen. Closing the window does not set it.</summary>
    public static bool Quitting { get; set; }

    public static MainWindow? Shell { get; private set; }

    public static string Version
    {
        get
        {
            try { return typeof(App).Assembly.GetName().Version?.ToString(3) ?? "0.0.0"; }
            catch { return "0.0.0"; }
        }
    }

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) =>
        {
            // An unhandled exception in a run must be logged and reported, never silent.
            AppLog.Error("unhandled: " + (e.Exception?.ToString() ?? e.Message));
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        // One instance, one archive at a time: two runs writing the same folder is the one thing
        // this app's .part handling cannot survive.
        _single = new Mutex(true, @"Local\ProjectArchiver.Windows", out bool first);
        if (!first)
        {
            Quit();
            return;
        }

        AppLog.Init(Version);
        AppLog.Info("app started");

        // A capture run is the app photographing itself for the build, not a person using it:
        // no tray icon and no notification registration, because neither belongs on a build
        // machine and both would outlive the run.
        CaptureMode.Parse(Environment.GetCommandLineArgs());
        if (!CaptureMode.Requested)
        {
            Notify.Register();

            // The tray icon is optional: if Windows refuses it the app still runs and X still ends it.
            TrayIcon.Start();
        }

        Words.Lang = AppLog.CurrentSettings().Lang == "en" ? "en" : "ar";

        Shell = new MainWindow();
        Shell.Activate();

        if (CaptureMode.Requested) _ = CaptureMode.RunAsync(Shell);
    }

    public static void Quit()
    {
        Quitting = true;
        try { TrayIcon.Current?.Dispose(); } catch { /* already gone */ }
        try { _single?.ReleaseMutex(); } catch { /* not held */ }
        try { Current.Exit(); } catch { Environment.Exit(0); }
    }
}

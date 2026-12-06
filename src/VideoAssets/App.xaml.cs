using System;
using Microsoft.UI.Xaml;
using VideoAssets.Services;

namespace VideoAssets;

public partial class App : Application
{
    public static MainWindow? Main { get; private set; }

    /// <summary>Which list the marks page is showing when it opens.</summary>
    public static Pages.MarksMode MarkMode { get; set; } = Pages.MarksMode.Favourites;

    public App()
    {
        Log.Info("App: constructor");
        try
        {
            InitializeComponent();
        }
        catch (Exception ex)
        {
            Log.Fatal("The application resources could not be loaded", ex);
            Environment.Exit(1);
            return;
        }

        UnhandledException += (_, e) =>
        {
            Log.Fatal("An unhandled exception stopped Video Assets", e.Exception);
            e.Handled = true;
            Environment.Exit(1);
        };

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Log.Fatal("An unhandled exception stopped Video Assets", e.ExceptionObject as Exception);
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Log.Info("App: launching");

        // One copy only: a second launch is someone asking for the window they already have.
        if (!SingleInstance.Take())
        {
            SingleInstance.Raise();
            Environment.Exit(0);
            return;
        }

        Workspace.Load();
        Loc.Load();
        Log.Info("Language: " + (Loc.IsArabic ? "ar" : "en"));
        Main = new MainWindow();

        var ui = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        SingleInstance.Listen(() =>
        {
            if (ui is null) return;
            ui.TryEnqueue(() => Main?.BringForward());
        });

        Main.Activate();
        Log.Info("App: window active");
    }

    public static void Shutdown()
    {
        SingleInstance.Stop();

        try
        {
            Workspace.Flush();
        }
        catch (Exception ex)
        {
            Log.Warn($"App: could not save on close ({ex.Message})");
        }
    }
}

using System;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using Transfer.Services;

namespace Transfer;

public partial class App : Application
{
    /// <summary>True only when something really means to end the app: the tray's Quit.</summary>
    public static bool Quitting { get; set; }

    public static Tray? Icon { get; private set; }
    public static MainWindow? Main { get; private set; }
    public static AppSettings Settings { get; private set; } = new();

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) =>
        {
            try
            {
                System.IO.Directory.CreateDirectory(AppSettings.Dir);
                System.IO.File.AppendAllText(System.IO.Path.Combine(AppSettings.Dir, "crash.log"),
                    $"{DateTime.Now:O} {e.Exception}\n");
            }
            catch { }
        };
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        // One window, one icon. A second launch hands over and leaves.
        var instance = AppInstance.FindOrRegisterForKey("Transfer");
        if (!instance.IsCurrent)
        {
            await instance.RedirectActivationToAsync(AppInstance.GetCurrent().GetActivatedEventArgs());
            Environment.Exit(0);
            return;
        }

        Settings = AppSettings.Load();
        Localization.Set(Settings.Language == "en" ? Lang.English : Lang.Arabic);

        Main = new MainWindow(Settings);
        Main.Activate();

        Icon = new Tray();
        Icon!.Open += () => Main?.ShowWindow();
        Icon!.ToggleLanguage += () => Main?.DispatcherQueue.TryEnqueue(() =>
        {
            Localization.Toggle();
            Settings.Language = Localization.IsArabic ? "ar" : "en";
            Settings.Save();
            Icon?.Build(Localization.IsArabic ? "نقل" : "Transfer");
            Main?.Render();
        });
        Icon!.Exit += () =>
        {
            Quitting = true;
            Icon?.Dispose();
            Exit();
        };
        Tray.Build(Localization.IsArabic ? "نقل" : "Transfer");
    }
}

using System;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;

namespace MatboHub.Services;

/// <summary>
/// The one notification the Hub sends: an update finished, and here is the button that opens it.
/// It exists because the Hub must not put its own window in front of someone who is working -
/// so the update lands quietly and the notification is what says so. Every failure here is a log
/// line and nothing more: a missing notification never stops an install.
/// </summary>
public static class Notify
{
    private static bool _registered;
    private static bool _failed;

    /// <summary>Asks Windows for permission to put a notification in the Action Center, once.</summary>
    public static void Register()
    {
        if (_registered || _failed) return;

        try
        {
            AppNotificationManager.Default.NotificationInvoked += OnInvoked;
            AppNotificationManager.Default.Register();
            _registered = true;
            Log.Info("Notify: the Action Center can be reached");
        }
        catch (Exception ex)
        {
            _failed = true;
            Log.Warn($"Notify: notifications are not available on this machine ({ex.Message})");
        }
    }

    /// <summary>
    /// "{version} is installed, open it". The button carries one argument, which is what Windows
    /// hands back when it is pressed - whether the Hub was running or had to be started for it.
    /// </summary>
    public static void UpdateReady(string version)
    {
        try
        {
            Register();
            if (!_registered) return;

            var title = Localization.T("notify.updated");
            var note = new AppNotificationBuilder()
                .AddText("MatboHub")
                .AddText(string.Format(title, version))
                .AddButton(new AppNotificationButton(Localization.T("notify.open")).AddArgument("action", "open"))
                .BuildNotification();

            AppNotificationManager.Default.Show(note);
            Log.Info($"Notify: {version} is installed, the Action Center says so");
        }
        catch (Exception ex)
        {
            Log.Warn($"Notify: the notification was not shown ({ex.Message})");
        }
    }

    private static void OnInvoked(AppNotificationManager sender, AppNotificationActivatedEventArgs args)
    {
        try
        {
            var argument = args?.Argument ?? "";
            Log.Info($"Notify: pressed ({argument})");
            App.Main?.DispatcherQueue.TryEnqueue(() => App.ShowMainWindow());
        }
        catch (Exception ex)
        {
            Log.Warn($"Notify: the press could not be handled ({ex.Message})");
        }
    }
}

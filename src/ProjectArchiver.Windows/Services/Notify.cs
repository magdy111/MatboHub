using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;
using ProjectArchiver.Core;

namespace ProjectArchiver.Services;

/// <summary>
/// The notification that says a run finished. It is the difference between a copy that takes
/// twenty minutes and twenty minutes of watching a progress bar: he can go and do something else
/// and be told.
/// </summary>
public static class Notify
{
    private static bool _ready;

    public static void Register()
    {
        try
        {
            AppNotificationManager.Default.Register();
            _ready = true;
        }
        catch (Exception ex)
        {
            // A machine that refuses notifications still gets the result in the window; the app is
            // not allowed to fail to start over a toast.
            AppLog.Warn("notifications: could not register (" + ex.Message + ")");
        }
    }

    public static void Done(int files, string size) =>
        Show(Words.Rtl ? "تمّت الأرشفة" : "Archive finished", files + " · " + size);

    public static void Restored(int files, string size) =>
        Show(Words.Rtl ? "تمّت الاستعادة" : "Restore finished", files + " · " + size);

    public static void Failed(string message) =>
        Show(Words.Rtl ? "لم تكتمل العملية" : "The run did not finish", message);

    private static void Show(string title, string body)
    {
        if (!_ready) return;
        try
        {
            var notification = new AppNotificationBuilder()
                .AddText(title)
                .AddText(body)
                .BuildNotification();
            AppNotificationManager.Default.Show(notification);
        }
        catch (Exception ex)
        {
            AppLog.Warn("notifications: could not show (" + ex.Message + ")");
        }
    }
}

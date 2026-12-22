using System;

namespace MatboHub.Services;

/// <summary>
/// Why the Hub's motion is not running. Each one is a state the system reports, never a guess:
/// the session is locked, the window is not on screen, another app is fullscreen in front, or the
/// machine is drawing from its battery.
/// </summary>
public enum MotionReason
{
    None = 0,
    Hidden,
    FullScreen,
    Battery,
    Locked
}

/// <summary>
/// The one decision behind the motion gate, kept apart from the calls that read the system so it
/// can be tested without a desktop. The order matters: the lock is the strongest reason, and a
/// window that is not on screen beats anything that is happening behind it.
/// </summary>
public static class MotionRules
{
    public static MotionReason Decide(bool locked, bool hidden, bool fullScreen, bool onBattery)
    {
        if (locked) return MotionReason.Locked;
        if (hidden) return MotionReason.Hidden;
        if (fullScreen) return MotionReason.FullScreen;
        if (onBattery) return MotionReason.Battery;
        return MotionReason.None;
    }

    /// <summary>Motion runs only when nothing above is true.</summary>
    public static bool Paused(MotionReason reason) => reason != MotionReason.None;

    /// <summary>The word the log and the page use for a reason. One spelling on both shells.</summary>
    public static string Key(MotionReason reason) => reason switch
    {
        MotionReason.Hidden => "tray",
        MotionReason.FullScreen => "fullscreen",
        MotionReason.Battery => "battery",
        MotionReason.Locked => "locked",
        _ => "on"
    };

    /// <summary>
    /// A machine with no battery is never "on battery", and a reading Windows could not take is
    /// not a reason to stop anything: both come back as false.
    /// </summary>
    public static bool OnBattery(byte acLineStatus, byte batteryFlag) =>
        acLineStatus == 0 && batteryFlag != 128 && batteryFlag != 255;

    /// <summary>
    /// Windows' own notification state, read through SHQueryUserNotificationState, says whether a
    /// fullscreen app or a presentation owns the screen. The Hub itself being in front is not one
    /// of those: its own fullscreen page still moves.
    /// </summary>
    public static bool FullScreenFrom(int notificationState, bool hubInFront) =>
        !hubInFront && (notificationState == 2 || notificationState == 3 || notificationState == 4);
}

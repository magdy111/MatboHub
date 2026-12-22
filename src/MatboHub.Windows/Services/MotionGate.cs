using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace MatboHub.Services;

/// <summary>
/// The gate in front of the Hub's motion. Every second it asks Windows four questions - is the
/// session locked, is the window on screen, is a fullscreen app in front, is the machine on its
/// battery - and tells the page and the XAML shell when the answer changes. Nothing here guesses
/// from a timer or from what the user was doing; every answer is read from the system, and the
/// moment a state changes the motion comes back.
/// </summary>
public static class MotionGate
{
    private static readonly object Gate = new();
    private static Timer? _timer;
    private static IntPtr _window;
    private static MotionReason _reason = MotionReason.None;
    private static bool _started;
    private static int _failing;

    /// <summary>The state the Hub is in right now.</summary>
    public static MotionReason Reason
    {
        get { lock (Gate) return _reason; }
    }

    public static bool Paused => MotionRules.Paused(Reason);

    /// <summary>Raised on the thread that noticed the change, for the XAML shell's own motion.</summary>
    public static event Action<MotionReason>? Changed;

    /// <summary>
    /// Starts watching. The window handle is what the visibility question is asked about; a Hub
    /// started with Windows has no window at all, and that is "hidden" without asking anyone.
    /// </summary>
    public static void Start(IntPtr window)
    {
        lock (Gate)
        {
            _window = window;
            if (_started) return;
            _started = true;
            _timer = new Timer(_ => Evaluate(), null, TimeSpan.Zero, TimeSpan.FromSeconds(1));
        }

        Log.Info("Motion: watching the session, the screen, the foreground app and the power line");
    }

    /// <summary>The window was shown or hidden: the answer is wanted now, not up to a second later.</summary>
    public static void NoteWindow(IntPtr window)
    {
        lock (Gate)
        {
            _window = window;
            if (!_started) return;
        }

        Evaluate();
    }

    public static void Stop()
    {
        lock (Gate)
        {
            _timer?.Dispose();
            _timer = null;
            _started = false;
        }
    }

    private static void Evaluate()
    {
        try
        {
            var window = IntPtr.Zero;
            lock (Gate) window = _window;

            var hidden = window == IntPtr.Zero || !IsWindowVisible(window) || IsIconic(window);
            var locked = SessionLocked();

            // The notification state is Windows' own answer to "does a fullscreen app or a
            // presentation own the screen right now". A reading that fails is not a reason to
            // stop anything, so it counts as "nothing in front".
            var notification = 0;
            if (SHQueryUserNotificationState(out var state) == 0) notification = state;

            var hubInFront = window != IntPtr.Zero && GetForegroundWindow() == window;
            var fullScreen = MotionRules.FullScreenFrom(notification, hubInFront);

            var onBattery = false;
            if (GetSystemPowerStatus(out var power))
            {
                onBattery = MotionRules.OnBattery(power.ACLineStatus, power.BatteryFlag);
            }

            var reason = MotionRules.Decide(locked, hidden, fullScreen, onBattery);

            MotionReason previous;
            lock (Gate)
            {
                previous = _reason;
                _reason = reason;
            }

            if (previous == reason) return;

            Log.Info($"Motion: {MotionRules.Key(previous)} -> {MotionRules.Key(reason)}" +
                     $" (locked={locked}, hidden={hidden}, fullscreen={fullScreen}, battery={onBattery})");

            SharedUi.SetMotion(reason);
            Changed?.Invoke(reason);
        }
        catch (Exception ex)
        {
            // A gate that throws would stop the motion for good, so it says so once and keeps
            // asking. Nothing about the Hub's behaviour depends on this succeeding.
            if (Interlocked.Exchange(ref _failing, 1) == 0)
            {
                Log.Warn($"Motion: the state could not be read ({ex.Message}), leaving the motion on");
            }
        }
    }

    /// <summary>
    /// A locked session has no input desktop to open. Reading it is the cheapest honest answer:
    /// it needs no window, no notification registration, and no assumption about which build of
    /// Windows is running.
    /// </summary>
    private static bool SessionLocked()
    {
        var desktop = OpenInputDesktop(0, false, 0x0001 /* DESKTOP_READOBJECTS */);
        if (desktop == IntPtr.Zero) return true;
        CloseDesktop(desktop);
        return false;
    }

    // -- what Windows says -------------------------------------------------------------

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS status);

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int state);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr window);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseDesktop(IntPtr desktop);
}

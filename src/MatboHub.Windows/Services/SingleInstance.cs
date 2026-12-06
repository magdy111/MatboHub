using System;
using System.Threading;

namespace MatboHub.Services;

/// <summary>
/// A second copy of the Hub asks the running one to come forward, then leaves.
///
/// Windows gives one process no way to raise another's window, so the two talk through a named
/// event that only the copy holding the lock listens on. Nothing is written to disk, nothing is
/// sent anywhere, and a copy that is started at sign-in (--tray) does not ask for a window.
/// </summary>
public static class SingleInstance
{
    /// <summary>Per user session, like the lock itself: two users on one machine never meet.</summary>
    public const string EventName = @"Local\MatboHub.Raise";

    private static EventWaitHandle? _signal;
    private static Thread? _listener;
    private static volatile bool _stopping;

    /// <summary>The copy that owns the lock listens. Called once, right after it takes the lock.</summary>
    public static void Listen(Action onRaise)
    {
        try
        {
            _signal = new EventWaitHandle(false, EventResetMode.AutoReset, EventName);

            _listener = new Thread(() =>
            {
                while (!_stopping)
                {
                    try
                    {
                        if (!_signal.WaitOne(1000)) continue;
                        if (_stopping) return;
                        Log.Info("Single instance: a second copy asked for the window");
                        onRaise();
                    }
                    catch (Exception ex)
                    {
                        Log.Warn($"Single instance: the listener stopped ({ex.Message})");
                        return;
                    }
                }
            })
            {
                IsBackground = true,
                Name = "MatboHub single instance"
            };

            _listener.Start();
            Log.Info("Single instance: listening for a second launch");
        }
        catch (Exception ex)
        {
            // A Hub that cannot listen still runs; the second copy only loses its window raise.
            Log.Warn($"Single instance: could not listen for a second launch ({ex.Message})");
        }
    }

    /// <summary>The copy that lost the lock asks the running one to show itself.</summary>
    public static void Raise()
    {
        try
        {
            if (!EventWaitHandle.TryOpenExisting(EventName, out var handle))
            {
                Log.Warn("Single instance: the running copy is not listening, nothing to raise");
                return;
            }

            using (handle)
            {
                handle.Set();
            }

            Log.Info("Single instance: asked the running copy to show its window");
        }
        catch (Exception ex)
        {
            Log.Warn($"Single instance: the running copy could not be asked ({ex.Message})");
        }
    }

    public static void Stop()
    {
        _stopping = true;

        try { _signal?.Set(); } catch { /* the listener is going away anyway */ }
        try { _signal?.Dispose(); } catch { }
    }
}

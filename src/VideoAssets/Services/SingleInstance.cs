using System;
using System.Threading;

namespace VideoAssets.Services;

/// <summary>
/// One Video Assets at a time. Two copies on one machine read and write the same index file, so
/// one of them silently loses the other's notes and favourites; and two windows on one project
/// is not something anyone asked for.
///
/// A second launch asks the running copy to come forward and then leaves. The two talk through a
/// named event, so nothing is written to disk and nothing leaves the machine.
/// </summary>
public static class SingleInstance
{
    /// <summary>Per user session: a second user on the same machine runs their own copy.</summary>
    private const string MutexName = @"Local\VideoAssets.SingleInstance";
    private const string EventName = @"Local\VideoAssets.Raise";

    private static Mutex? _mutex;
    private static EventWaitHandle? _signal;
    private static Thread? _listener;
    private static volatile bool _stopping;

    /// <summary>True when this copy is the one that runs.</summary>
    public static bool Take()
    {
        try
        {
            _mutex = new Mutex(false, MutexName);

            try
            {
                if (_mutex.WaitOne(TimeSpan.Zero))
                {
                    Log.Info("Single instance: this copy owns Video Assets");
                    return true;
                }
            }
            catch (AbandonedMutexException)
            {
                Log.Info("Single instance: the previous copy did not let go cleanly, taking over");
                return true;
            }

            Log.Info("Single instance: Video Assets is already running, asking for its window");
            return false;
        }
        catch (Exception ex)
        {
            // A check that cannot be made is not a reason to refuse to run.
            Log.Warn($"Single instance: the check failed, starting anyway ({ex.Message})");
            return true;
        }
    }

    /// <summary>The copy that owns the lock listens for a second launch.</summary>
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
                        Log.Info("Single instance: a second launch asked for the window");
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
                Name = "Video Assets single instance"
            };

            _listener.Start();
            Log.Info("Single instance: listening for a second launch");
        }
        catch (Exception ex)
        {
            Log.Warn($"Single instance: could not listen for a second launch ({ex.Message})");
        }
    }

    /// <summary>The copy that is leaving asks the running one to show itself.</summary>
    public static void Raise()
    {
        try
        {
            if (!EventWaitHandle.TryOpenExisting(EventName, out var handle))
            {
                Log.Warn("Single instance: the running copy is not listening, nothing to raise");
                return;
            }

            using (handle) handle.Set();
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
        try { _mutex?.ReleaseMutex(); } catch { /* not owned here */ }
        try { _mutex?.Dispose(); } catch { }
    }
}

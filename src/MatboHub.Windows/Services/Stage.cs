using System;
using System.Diagnostics;

namespace MatboHub.Services;

/// <summary>
/// The step the Hub is on, said out loud while it runs. A window that stops answering leaves no
/// trace of what it was doing; with this, the hang watch can write the last step the Hub reached,
/// so the next report names it instead of leaving a guess.
///
/// A step can be marked as a wait - a download, a check over the network, an install - because
/// those are supposed to take longer than a couple of seconds and are not a hang.
/// </summary>
public static class Stage
{
    private static readonly object Gate = new();
    private static string _name = "";
    private static DateTimeOffset _since = DateTimeOffset.MinValue;
    private static bool _wait;
    private static int _sequence;

    /// <summary>Starts a step. Nested steps replace the outer one, which is what a report wants:
    /// the innermost thing that was happening when the window stopped answering.</summary>
    public static void Begin(string name, bool wait = false)
    {
        lock (Gate)
        {
            _name = name;
            _since = DateTimeOffset.Now;
            _wait = wait;
            _sequence++;
        }
    }

    /// <summary>Ends a step, and says so when it took long enough to be worth a line.</summary>
    public static void End(string name)
    {
        string finished;
        double seconds;
        lock (Gate)
        {
            if (!string.Equals(_name, name, StringComparison.Ordinal)) return;
            finished = _name;
            seconds = (DateTimeOffset.Now - _since).TotalSeconds;
            _name = "";
            _since = DateTimeOffset.MinValue;
            _wait = false;
        }

        if (seconds >= HangWatch.SlowSeconds)
        {
            Log.Info($"Stage: '{finished}' finished after {seconds:0.#} s");
        }
    }

    /// <summary>A step that is over the moment it is written, kept for the timeline in the log.</summary>
    public static void Note(string name) => Log.Info($"Stage: {name}");

    /// <summary>The step running now, how long it has been running, and whether it is a wait.</summary>
    public static bool Current(out string name, out double seconds, out bool wait, out int sequence)
    {
        lock (Gate)
        {
            name = _name;
            seconds = _name.Length == 0 ? 0 : (DateTimeOffset.Now - _since).TotalSeconds;
            wait = _wait;
            sequence = _sequence;
            return _name.Length != 0;
        }
    }

    /// <summary>A step that has not changed since it began, for the hang watch to remember.</summary>
    public static long StartedTicks
    {
        get { lock (Gate) return _since.UtcTicks; }
    }
}

/// <summary>
/// The hang watch: one thread of its own, once a second, asking whether the Hub has been on the
/// same step for more than two seconds. A step that is a wait is skipped - a download is not a
/// hang - and a step that stays too long is written once when it crosses the line and then every
/// ten seconds, so a log is readable rather than a stream of the same line.
/// </summary>
public static class HangWatch
{
    /// <summary>Anything on one step for longer than this is written down.</summary>
    public const double SlowSeconds = 2.0;

    private const int RepeatSeconds = 10;

    private static Thread? _thread;
    private static volatile bool _stop;

    public static void Start()
    {
        if (_thread is not null) return;
        _thread = new Thread(Loop)
        {
            IsBackground = true,
            Name = "MatboHub hang watch"
        };
        _thread.Start();
        Log.Info("Hang watch: one thread, one question a second");
    }

    public static void Stop() => _stop = true;

    private static void Loop()
    {
        var lastStep = -1;
        var lastBucket = -1;

        while (!_stop)
        {
            try
            {
                Thread.Sleep(1000);

                if (!Stage.Current(out var name, out var seconds, out var wait, out var sequence)) continue;
                if (wait || seconds < SlowSeconds) continue;

                var bucket = (int)(seconds / RepeatSeconds);
                if (sequence == lastStep && bucket == lastBucket) continue;

                lastStep = sequence;
                lastBucket = bucket;

                Log.Warn($"Hang watch: '{name}' has been running for {seconds:0.#} s" +
                         (bucket == 0 ? "" : " (still)"));
            }
            catch (Exception ex)
            {
                // A watch that stops watching is worse than none: it says so once and keeps going.
                Debug.WriteLine("Hang watch: " + ex.Message);
            }
        }
    }
}

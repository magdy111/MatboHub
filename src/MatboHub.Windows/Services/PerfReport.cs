using System;
using System.Threading.Tasks;

namespace MatboHub.Services;

/// <summary>
/// The frame line, when it should travel. PerfProbe only records; this is the one place that
/// decides to send, and it sends at most once per launch, on a delay, off the measuring thread.
///
/// Nothing here runs on a scroll or on a navigation: the probe hands over a line and a flag, and
/// one timer is started for the whole session, however many times the probe fires. A launch
/// whose surfaces all held the budget never starts the timer at all.
/// </summary>
public static class PerfReport
{
    /// <summary>Long enough that a line measured during a scroll is not sent in the middle of one.</summary>
    private static readonly TimeSpan Settle = TimeSpan.FromSeconds(20);

    private static readonly object Gate = new();
    private static string _miss = "";
    private static bool _scheduled;
    private static bool _sent;

    /// <summary>
    /// Called by the probe with the finished line and whether it missed the budget. Cheap on
    /// purpose: a lock, a flag, and at most one timer for the whole run.
    /// </summary>
    public static void Note(string line, bool missed)
    {
        if (!missed || string.IsNullOrWhiteSpace(line)) return;

        lock (Gate)
        {
            if (_miss.Length == 0) _miss = line;
            if (_scheduled || _sent) return;
            _scheduled = true;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(Settle).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // A delay that cannot run is not a reason to lose the line: send it now.
            }

            Send();
        });
    }

    private static void Send()
    {
        string line;
        lock (Gate)
        {
            if (_sent) return;
            _sent = true;
            line = _miss;
        }

        if (line.Length == 0) return;
        AutoReport.Perf(line);
    }
}

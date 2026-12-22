using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace MatboHub.Services;

/// <summary>
/// Waiting for an app to close before its files are replaced. A single "end it now" is a request,
/// not a promise: an app that is saving, or one that shows a prompt, is still there a moment
/// later, and the install then fails on a file that is in use with nothing said about why. This
/// waits, then answers with what is still running so the page can tell the person.
/// </summary>
public static class ProcessWait
{
    public static readonly TimeSpan Default = TimeSpan.FromSeconds(20);
    public const int PollMilliseconds = 250;

    /// <summary>The processes with this name, other than the one asking. Empty when none are left.</summary>
    public static string[] Running(string exeNameWithoutExtension)
    {
        var left = new List<string>();
        Process[] found;
        try
        {
            found = Process.GetProcessesByName(exeNameWithoutExtension);
        }
        catch (Exception ex)
        {
            Log.Warn($"Install: the running processes could not be listed ({ex.Message})");
            return Array.Empty<string>();
        }

        foreach (var process in found)
        {
            using (process)
            {
                try
                {
                    if (process.Id == Environment.ProcessId) continue;
                    left.Add($"{process.ProcessName} ({process.Id})");
                }
                catch (Exception)
                {
                    // A process that vanished while it was being read is gone, which is the answer.
                }
            }
        }

        return left.ToArray();
    }

    /// <summary>
    /// Waits until every process of that name has gone, or the time is up. Returns what is still
    /// running: an empty array means the files are free.
    /// </summary>
    public static async Task<string[]> WaitAsync(string exeNameWithoutExtension, TimeSpan timeout,
        CancellationToken token = default)
    {
        var started = DateTimeOffset.UtcNow;
        while (true)
        {
            var left = Running(exeNameWithoutExtension);
            var waited = (DateTimeOffset.UtcNow - started).TotalSeconds;

            if (ProcessWaitRules.Decide(left.Length, waited, timeout.TotalSeconds) == ProcessWaitRules.Verdict.Free)
            {
                if (waited >= 1) Log.Info($"Install: {exeNameWithoutExtension} closed after {waited:0.#} s");
                return left;
            }

            if (ProcessWaitRules.Decide(left.Length, waited, timeout.TotalSeconds) == ProcessWaitRules.Verdict.StillRunning)
            {
                Log.Warn($"Install: {exeNameWithoutExtension} is still running after {waited:0.#} s ({string.Join(", ", left)})");
                return left;
            }

            try
            {
                await Task.Delay(PollMilliseconds, token);
            }
            catch (OperationCanceledException)
            {
                return Running(exeNameWithoutExtension);
            }
        }
    }
}

/// <summary>The decision above, kept apart so it can be tested without any process at all.</summary>
public static class ProcessWaitRules
{
    public enum Verdict { Wait, Free, StillRunning }

    public static Verdict Decide(int running, double waitedSeconds, double timeoutSeconds)
    {
        if (running <= 0) return Verdict.Free;
        return waitedSeconds >= timeoutSeconds ? Verdict.StillRunning : Verdict.Wait;
    }
}

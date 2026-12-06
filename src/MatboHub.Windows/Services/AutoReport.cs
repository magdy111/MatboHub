using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using MatboHub.Models;

namespace MatboHub.Services;

/// <summary>
/// The log goes by itself when something really fails: an app that would not install, the Hub
/// coming down, or a new build that did not start and had to be put back. Not on a launch, not
/// on an update check, not while the Hub is being used.
///
/// The rules are all local, so a broken release cannot turn into a flood:
///   - one report per distinct failure; the same failure again is not sent again
///   - three a day at most, and forty different failures for the life of the machine
///   - a report that cannot go now is kept and goes on a later start, once
///   - when the server answers "slow down", nothing is sent until its own wait is over
///   - what is sent is exactly what the button sends: the summary and the log tail, with the
///     user's folder and the machine name taken out. No library paths, no file names, nothing
///     about what he is working on.
///
/// It reads nothing about any other program: no process list, no memory, no hooks, no driver,
/// no service. The only thing it opens is the Hub's own log file.
/// </summary>
public static class AutoReport
{
    /// <summary>Reports in one day, across every kind. The server has its own daily cap too.</summary>
    private const int MaxPerDay = 3;

    /// <summary>Frame reports in one day, counted apart so one can never eat a failure's allowance.</summary>
    private const int MaxPerfPerDay = 1;

    /// <summary>Different failures remembered for the life of the machine.</summary>
    private const int MaxDistinct = 40;

    /// <summary>Reports kept waiting. A queue longer than this is a flood, not a fault.</summary>
    private const int MaxPending = 3;

    /// <summary>How long a failure is remembered before the same one could be sent again.</summary>
    private static readonly TimeSpan Memory = TimeSpan.FromDays(180);

    /// <summary>The longest a report may hold up a process that is already on its way out.</summary>
    private static readonly TimeSpan FatalWait = TimeSpan.FromSeconds(6);

    private static readonly object Gate = new();
    private static bool _sending;

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    private static string StateFile => Path.Combine(Log.DataDirectory, "autoreport.json");

    /// <summary>
    /// Called where something failed. Never throws, never holds up the interface, and does
    /// nothing at all when this failure was already reported.
    /// </summary>
    /// <param name="kind">"crash", "install" or "startup". It is shown in the report.</param>
    /// <param name="appId">The app the failure belongs to, or "matbo-hub" for the Hub itself.</param>
    /// <param name="detail">One line saying what happened. It becomes the report's title.</param>
    /// <param name="waitForSend">True only where the process is about to exit.</param>
    public static void Failure(string kind, string appId, string detail, bool waitForSend = false)
    {
        try
        {
            if (Log.DataDirectoryOverride is not null)
            {
                // The elevated install child shares the user's data folder, and the copy that is
                // waiting for its answer reports the failure. Sending here would double it and
                // would race that copy for the queue file.
                return;
            }

            if (!Enabled())
            {
                Log.Info("Auto report: switched off in settings, nothing sent");
                return;
            }

            var summary = BuildSummary(appId, detail);
            var log = LogReport.TailForReport();
            var sig = Signature(kind, appId, detail);

            lock (Gate)
            {
                var state = Load();

                if (state.Sent.Any(e => e.Sig == sig) || state.Pending.Any(e => e.Sig == sig) || state.Dropped.Contains(sig))
                {
                    Log.Info($"Auto report: this {kind} failure for {appId} was already reported, not sending again");
                    return;
                }

                if (state.Sent.Count >= MaxDistinct)
                {
                    Log.Warn("Auto report: this machine has already reported the most different failures it may");
                    return;
                }

                if (SentToday(state) >= MaxPerDay)
                {
                    Log.Warn($"Auto report: {MaxPerDay} reports were already sent today, this one stays unsent");
                    return;
                }

                state.Pending.Add(new Entry
                {
                    Sig = sig,
                    Kind = kind,
                    App = appId,
                    Summary = summary,
                    Log = log,
                    At = DateTimeOffset.Now.ToString("o")
                });

                while (state.Pending.Count > MaxPending) state.Pending.RemoveAt(0);
                Save(state);
            }

            Log.Info($"Auto report: {kind} failure for {appId} is queued");

            if (waitForSend)
            {
                // A process on its way out cannot leave this to a background task, so it waits,
                // but only for a few seconds. Whatever is left stays in the queue for next start.
                Task.Run(() => FlushAsync()).Wait(FatalWait);
            }
            else
            {
                _ = Task.Run(() => FlushAsync());
            }
        }
        catch (Exception ex)
        {
            // Reporting must never be the thing that breaks the app.
            Log.Warn($"Auto report: {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>
    /// One frame measurement that missed the budget, on the same pipe as a failure and with the
    /// same redaction. It is not a failure: it is the one thing the app can say about how it
    /// actually drew. It is bounded harder than a failure is, one a day, and the caller allows
    /// one a launch, so a scroll loop can never turn into a stream of reports.
    /// </summary>
    /// <param name="line">The frame line, exactly as it was written to the log.</param>
    public static void Perf(string line)
    {
        try
        {
            if (Log.DataDirectoryOverride is not null) return;

            if (!Enabled())
            {
                Log.Info("Auto report: switched off in settings, the frame line stays in the log");
                return;
            }

            if (string.IsNullOrWhiteSpace(line)) return;

            var detail = LogReport.Sanitise(line.Trim());
            var summary = LogReport.SummaryBlock("matbo-hub", "MatboHub") + Environment.NewLine
                          + "Frame time:" + Environment.NewLine + detail;
            var sig = Signature("perf", "matbo-hub", detail);

            lock (Gate)
            {
                var state = Load();

                if (state.Sent.Any(e => e.Sig == sig) || state.Pending.Any(e => e.Sig == sig) || state.Dropped.Contains(sig))
                {
                    Log.Info("Auto report: this frame line was already reported, not sending again");
                    return;
                }

                if (PerfToday(state) >= MaxPerfPerDay)
                {
                    Log.Info($"Auto report: {MaxPerfPerDay} frame report a day is the limit, this one stays in the log");
                    return;
                }

                state.Pending.Add(new Entry
                {
                    Sig = sig,
                    Kind = "perf",
                    App = "matbo-hub",
                    Summary = summary,
                    Log = "",
                    At = DateTimeOffset.Now.ToString("o")
                });

                while (state.Pending.Count > MaxPending) state.Pending.RemoveAt(0);
                Save(state);
            }

            Log.Info("Auto report: the frame line is queued");

            _ = Task.Run(() => FlushAsync());
        }
        catch (Exception ex)
        {
            Log.Warn($"Auto report: {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>Frame reports sent or waiting today.</summary>
    private static int PerfToday(State state)
    {
        var today = DateTimeOffset.Now.Date;
        var count = 0;
        foreach (var entry in state.Sent.Concat(state.Pending))
        {
            if (!string.Equals(entry.Kind, "perf", StringComparison.OrdinalIgnoreCase)) continue;
            if (DateTimeOffset.TryParse(entry.At, out var at) && at.LocalDateTime.Date == today) count++;
        }

        return count;
    }

    /// <summary>
    /// Sends whatever was kept because the machine was offline or the server was down. Called
    /// once on a normal start, in the background.
    /// </summary>
    public static async Task FlushAsync()
    {
        lock (Gate)
        {
            if (_sending) return;
            _sending = true;
        }

        try
        {
            var state = Load();
            if (state.Pending.Count == 0) return;

            if (Quiet(state))
            {
                Log.Info($"Auto report: the server asked to slow down, nothing is sent until {state.QuietUntil}");
                return;
            }

            foreach (var entry in state.Pending.ToList())
            {
                var version = string.Equals(entry.App, "matbo-hub", StringComparison.OrdinalIgnoreCase)
                    ? LogReport.HubVersionText()
                    : LogReport.AppVersionText(entry.App);

                var attempt = await LogReport
                    .PostOnlyAsync(entry.App, version, entry.Kind, entry.Summary, entry.Log)
                    .ConfigureAwait(false);

                if (attempt.Ok)
                {
                    lock (Gate)
                    {
                        var now = Load();
                        now.Pending.RemoveAll(e => e.Sig == entry.Sig);
                        now.Sent.Add(new Entry
                        {
                            Sig = entry.Sig,
                            Kind = entry.Kind,
                            App = entry.App,
                            At = DateTimeOffset.Now.ToString("o"),
                            Number = attempt.Number
                        });
                        Save(now);
                    }

                    Log.Info($"Auto report: sent the {entry.Kind} report for {entry.App}, issue {attempt.Number}");
                    continue;
                }

                if (attempt.Status == 429)
                {
                    // The server's own limit, not ours. Going quiet is the whole point of it.
                    var wait = Math.Clamp(attempt.RetryAfterSeconds, 3600, 86400);
                    lock (Gate)
                    {
                        var now = Load();
                        now.QuietUntil = DateTimeOffset.Now.AddSeconds(wait).ToString("o");
                        Save(now);
                    }

                    Log.Warn($"Auto report: the server asked to slow down, nothing more for {wait / 60} minutes");
                    return;
                }

                int refusals = 0;
                if (attempt.Status != 0 && attempt.Status != 408 && attempt.Status < 500)
                {
                    lock (Gate)
                    {
                        var now = Load();
                        var held = now.Pending.FirstOrDefault(e => e.Sig == entry.Sig);
                        if (held is not null)
                        {
                            held.Refusals++;
                            refusals = held.Refusals;
                            Save(now);
                        }
                    }
                }

                var step = ReportQueueRules.Decide(false, attempt.Status, refusals);
                if (step == ReportQueueRules.Step.Drop)
                {
                    lock (Gate)
                    {
                        var now = Load();
                        now.Pending.RemoveAll(e => e.Sig == entry.Sig);
                        now.Dropped.Add(entry.Sig);
                        while (now.Dropped.Count > 100) now.Dropped.RemoveAt(0);
                        Save(now);
                    }

                    Log.Warn($"Auto report: the {entry.Kind} report for {entry.App} was refused {refusals} times ({attempt.Message}), giving up on it so the others can go");
                    continue;
                }

                if (step == ReportQueueRules.Step.KeepAndContinue)
                {
                    Log.Warn($"Auto report: the {entry.Kind} report for {entry.App} was refused ({attempt.Message}); it stays queued and the next one is tried");
                    continue;
                }

                Log.Warn($"Auto report: the {entry.Kind} report for {entry.App} could not be sent ({attempt.Message}); it stays queued");
                return;
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Auto report: the queue could not be sent ({ex.GetType().Name}: {ex.Message})");
        }
        finally
        {
            lock (Gate) _sending = false;
        }
    }

    /// <summary>How many reports are waiting, for the settings page to say plainly.</summary>
    public static int PendingCount()
    {
        try
        {
            return Load().Pending.Count;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    /// <summary>The display name the Hub uses for an app id.</summary>
    private static string NameOf(string appId)
    {
        try
        {
            foreach (var entry in AppRegistry.All)
            {
                if (string.Equals(entry.Id, appId, StringComparison.OrdinalIgnoreCase)) return entry.Name;
            }
        }
        catch (Exception)
        {
            // the registry is compiled in; this cannot really fail
        }

        return string.IsNullOrWhiteSpace(appId) ? "MatboHub" : appId;
    }

    private static string BuildSummary(string appId, string detail)
    {
        var text = new StringBuilder();
        text.AppendLine(OneLine(detail));
        text.AppendLine();
        text.Append(LogReport.SummaryBlock(appId, NameOf(appId)));
        return text.ToString();
    }

    /// <summary>The first line of the summary becomes the issue title, so it is kept to one line.</summary>
    private static string OneLine(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "Something failed";
        text = LogReport.Sanitise(text);
        return Regex.Replace(text.Replace('\r', ' ').Replace('\n', ' '), @"\s+", " ").Trim();
    }

    /// <summary>
    /// The same failure twice is the same report. Numbers, codes and ids are taken out first,
    /// so "Install failed: 0x80070005" on two days is one failure, not two.
    /// </summary>
    private static string Signature(string kind, string appId, string detail)
    {
        var text = LogReport.Sanitise(detail ?? "");
        text = Regex.Replace(text, @"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}", "<id>");
        text = Regex.Replace(text, @"0x[0-9a-fA-F]+", "<code>");
        text = Regex.Replace(text, @"\d+", "#");
        text = Regex.Replace(text, @"\s+", " ").Trim().ToLowerInvariant();
        if (text.Length > 160) text = text.Substring(0, 160);

        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"{kind}|{appId}|{text}"));
        return Convert.ToHexString(bytes, 0, 8).ToLowerInvariant();
    }

    private static bool Enabled()
    {
        try
        {
            return SettingsStore.Load().AutoReport;
        }
        catch (Exception)
        {
            return true;
        }
    }

    private static bool Quiet(State state)
    {
        return DateTimeOffset.TryParse(state.QuietUntil, out var until) && until > DateTimeOffset.Now;
    }

    private static int SentToday(State state)
    {
        var today = DateTimeOffset.Now.Date;
        var count = 0;
        foreach (var entry in state.Sent)
        {
            if (DateTimeOffset.TryParse(entry.At, out var at) && at.LocalDateTime.Date == today) count++;
        }

        return count;
    }

    private static State Load()
    {
        try
        {
            if (!File.Exists(StateFile)) return new State();

            var state = JsonSerializer.Deserialize<State>(File.ReadAllText(StateFile), Options) ?? new State();
            if (state.Sent is null) state.Sent = new List<Entry>();
            if (state.Pending is null) state.Pending = new List<Entry>();
            if (state.Dropped is null) state.Dropped = new List<string>();

            // An old failure is forgotten rather than remembered forever.
            var cutoff = DateTimeOffset.Now - Memory;
            state.Sent.RemoveAll(e => !DateTimeOffset.TryParse(e.At, out var at) || at < cutoff);
            return state;
        }
        catch (Exception ex)
        {
            Log.Warn($"Auto report: the queue file could not be read ({ex.Message})");
            return new State();
        }
    }

    private static void Save(State state)
    {
        try
        {
            Directory.CreateDirectory(Log.DataDirectory);
            File.WriteAllText(StateFile, JsonSerializer.Serialize(state, Options));
        }
        catch (Exception ex)
        {
            Log.Warn($"Auto report: the queue file could not be written ({ex.Message})");
        }
    }

    private sealed class Entry
    {
        public string Sig { get; set; } = "";
        public string Kind { get; set; } = "";
        public string App { get; set; } = "";
        public string Summary { get; set; } = "";
        public string Log { get; set; } = "";
        public string At { get; set; } = "";
        public int Number { get; set; }
        public int Refusals { get; set; }
    }

    private sealed class State
    {
        public List<Entry> Sent { get; set; } = new();
        public List<Entry> Pending { get; set; } = new();
        public string QuietUntil { get; set; } = "";

        /// <summary>Signatures given up on after repeated refusals, so the same failure is not queued again.</summary>
        public List<string> Dropped { get; set; } = new();
    }
}

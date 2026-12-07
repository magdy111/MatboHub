using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace ProjectArchiver.Core;

/// <summary>
/// The app's own log, its settings and its own reports. It reads nothing about any other program:
/// no process list, no hooks, no watching. The only file it reads is this app's own log.
///
/// It writes to the same folder the Electron build uses, so the settings, the recent archive list
/// and the log carry over when he switches: %LOCALAPPDATA%\ProjectArchiver.
/// </summary>
public static class AppLog
{
    public const int MaxLogBytes = 1024 * 1024;
    private const int MaxFailuresADay = 3;
    private const int MaxSuccessesADay = 3;
    private const int MaxDistinct = 40;
    private const int MaxPending = 3;

    private static string _version = "0";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(12) };
    private static readonly object Gate = new();
    private static bool _sending;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static string DataDirectory { get; set; } = DefaultDataDirectory();

    private static string DefaultDataDirectory()
    {
        var over = Environment.GetEnvironmentVariable("PA_DATA");
        if (!string.IsNullOrEmpty(over)) return over;
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrEmpty(local))
            local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
        return Path.Combine(local, "ProjectArchiver");
    }

    public static string Endpoint =>
        Environment.GetEnvironmentVariable("PA_ENDPOINT") ?? "https://appshub-logs.magdy-matbouly.workers.dev";

    public static void Init(string version) => _version = version;

    public static string LogFile => Path.Combine(DataDirectory, "logs", "archiver.log");

    // ---------- settings ----------

    public sealed class Settings
    {
        [JsonPropertyName("log")] public bool Log { get; set; } = true;
        [JsonPropertyName("autoReport")] public bool AutoReport { get; set; } = true;
        [JsonPropertyName("recentArchives")] public List<string>? RecentArchives { get; set; }
        [JsonPropertyName("lastArchiveDir")] public string? LastArchiveDir { get; set; }
        [JsonPropertyName("lang")] public string? Lang { get; set; }

        /// <summary>Keys this build does not know about are kept, so the two builds can share the file.</summary>
        [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
    }

    public static Settings CurrentSettings()
    {
        try
        {
            var path = Path.Combine(DataDirectory, "settings.json");
            if (File.Exists(path))
            {
                var loaded = JsonSerializer.Deserialize<Settings>(File.ReadAllText(path), Json);
                if (loaded != null) return loaded;
            }
        }
        catch { /* an unreadable settings file falls back to the defaults */ }
        return new Settings();
    }

    public static Settings SetSettings(Action<Settings> change)
    {
        var settings = CurrentSettings();
        change(settings);
        try
        {
            Directory.CreateDirectory(DataDirectory);
            File.WriteAllText(Path.Combine(DataDirectory, "settings.json"), JsonSerializer.Serialize(settings, Json));
        }
        catch { /* a settings file that cannot be written is not worth failing a run over */ }
        return settings;
    }

    // ---------- the log ----------

    public static void Info(string message) => Write("INFO", message);
    public static void Warn(string message) => Write("WARN", message);
    public static void Error(string message) => Write("ERROR", message);

    private static void Write(string level, string message)
    {
        if (!CurrentSettings().Log) return;
        try
        {
            Directory.CreateDirectory(Path.Combine(DataDirectory, "logs"));
            var file = LogFile;
            try
            {
                if (new FileInfo(file).Length > MaxLogBytes)
                {
                    var older = file + ".1";
                    if (File.Exists(older)) File.Delete(older);
                    File.Move(file, older);
                }
            }
            catch { /* no log to rotate */ }

            File.AppendAllText(file,
                $"{DateTime.UtcNow:yyyy-MM-ddTHH:mm:ss.fffZ} [{level}] {Clean(message)}\n",
                new UTF8Encoding(false));
        }
        catch { /* a full disk is the run's problem, not the log's */ }
    }

    public static string Tail(int lines = 80)
    {
        try
        {
            var text = File.ReadAllText(LogFile).TrimEnd();
            var all = text.Split('\n');
            return string.Join("\n", all.Skip(Math.Max(0, all.Length - lines)));
        }
        catch { return ""; }
    }

    /// <summary>
    /// Anything that looks like a path is cut down to its extension, and the user's name and the
    /// machine's name never leave the machine. This is the only thing standing between a stack
    /// trace and the name of his client, so it errs towards cutting too much.
    /// </summary>
    public static string Clean(string? message)
    {
        var s = message ?? "";

        static string Extension(string p)
        {
            var m = Regex.Match(p.Trim(), @"(\.[A-Za-z0-9]{1,6})(?:\.part)?$");
            return m.Success ? m.Groups[1].Value : "";
        }

        s = Regex.Replace(s, @"(['""])((?:[A-Za-z]:[\\/]|/|\\\\)[^'""\n]*)\1",
            m => m.Groups[1].Value + "<path" + Extension(m.Groups[2].Value) + ">" + m.Groups[1].Value);
        s = Regex.Replace(s, @"[A-Za-z]:[\\/][^\n]*", m => "<path" + Extension(m.Value) + ">");
        s = Regex.Replace(s, @"\\\\[^\s""'<>|\n]+[^\n]*", "<unc>");
        s = Regex.Replace(s, @"(^|[\s=(])/(?:Users|home|Volumes|tmp|var|mnt|media|root)/[^\n]*",
            m => m.Groups[1].Value + "<path>");

        var user = Environment.UserName;
        var host = Environment.MachineName;
        if (user.Length > 2) s = s.Replace(user, "<user>", StringComparison.Ordinal);
        if (host.Length > 2) s = s.Replace(host, "<host>", StringComparison.Ordinal);
        return s;
    }

    private static string Bucket(long bytes) =>
        bytes < 1_000_000_000L ? "<1GB"
        : bytes < 10_000_000_000L ? "1-10GB"
        : bytes < 100_000_000_000L ? "10-100GB"
        : ">100GB";

    /// <summary>The one paragraph a report carries: what ran, how far it got, and nothing about what is in the project.</summary>
    public static string Summary(RunTrace trace, ArchiveException? error = null)
    {
        bool ok = error == null;
        string Show(int? v) => v?.ToString() ?? "-";

        var lines = new List<string>
        {
            $"kind: {(ok ? "success" : "failure")}",
            $"operation: {trace.Op}",
            $"app version: {_version}",
            $"os: {RuntimeInformation.OSDescription} {RuntimeInformation.ProcessArchitecture}",
            $"runtime: {RuntimeInformation.FrameworkDescription}",
            $"format detected: {trace.Kind ?? "none"}{(trace.App != null ? " (" + trace.App + ")" : "")}",
            $"project version (from file): {trace.Version ?? "unknown"}",
            $"stage reached: {trace.Stage}",
            $"media: used {Show(trace.Used)}, missing {Show(trace.Missing)}, not used {Show(trace.NotUsed)}, not followed {Show(trace.Unsupported)}, unreadable {Show(trace.Unreadable)}, files copied {Show(trace.Copied)}",
            $"media size: {(trace.Bytes != null ? Bucket(trace.Bytes.Value) : "-")}",
            $"restore mode: {trace.Mode ?? "n/a"}",
            $"conflict policy: {trace.Policy ?? "n/a"}",
            $"project file: {trace.Rewrite ?? "n/a"}",
            $"verify: {trace.Verify ?? "n/a"}",
        };

        if (error != null)
        {
            lines.Add($"error code: {(string.IsNullOrEmpty(error.Code) ? "none" : error.Code)}");
            lines.Add($"error: {Clean(error.Message)}");
            var frame = (error.StackTrace ?? "").Split('\n').Skip(1).FirstOrDefault()?.Trim() ?? "";
            lines.Add($"at: {Clean(frame)}");
        }

        return string.Join("\n", lines);
    }

    // ---------- reports ----------

    private sealed class QueuedReport
    {
        [JsonPropertyName("sig")] public string Sig { get; set; } = "";
        [JsonPropertyName("ok")] public bool Ok { get; set; }
        [JsonPropertyName("kind")] public string Kind { get; set; } = "";
        [JsonPropertyName("summary")] public string Summary { get; set; } = "";
        [JsonPropertyName("log")] public string Log { get; set; } = "";
        [JsonPropertyName("at")] public string At { get; set; } = "";
    }

    private sealed class SentReport
    {
        [JsonPropertyName("sig")] public string Sig { get; set; } = "";
        [JsonPropertyName("ok")] public bool Ok { get; set; }
        [JsonPropertyName("day")] public string Day { get; set; } = "";
        [JsonPropertyName("number")] public long Number { get; set; }
    }

    private sealed class ReportState
    {
        [JsonPropertyName("sent")] public List<SentReport> Sent { get; set; } = new();
        [JsonPropertyName("pending")] public List<QueuedReport> Pending { get; set; } = new();
        [JsonPropertyName("quietUntil")] public string QuietUntil { get; set; } = "";
    }

    private static string StateFile => Path.Combine(DataDirectory, "autoreport.json");

    private static ReportState LoadState()
    {
        try
        {
            if (File.Exists(StateFile))
            {
                var s = JsonSerializer.Deserialize<ReportState>(File.ReadAllText(StateFile), Json);
                if (s != null) return s;
            }
        }
        catch { /* a corrupt queue is a queue that starts again */ }
        return new ReportState();
    }

    private static void SaveState(ReportState state)
    {
        try
        {
            Directory.CreateDirectory(DataDirectory);
            File.WriteAllText(StateFile, JsonSerializer.Serialize(state, Json), new UTF8Encoding(false));
        }
        catch { /* nothing to do about it */ }
    }

    private static string Today() => DateTime.UtcNow.ToString("yyyy-MM-dd");

    /// <summary>
    /// Called where a run ended, successful or not. The rules are local, so a broken release cannot
    /// turn into a flood: one report per distinct case, three failures and three successes a day,
    /// forty distinct cases for the life of the machine, a short queue for when the machine is
    /// offline, and quiet when the server says slow down.
    /// </summary>
    public static void Report(RunTrace trace, ArchiveException? error = null)
    {
        try
        {
            var settings = CurrentSettings();
            if (!settings.AutoReport) { Info("auto report: off in settings, nothing sent"); return; }

            bool ok = error == null;
            var sig = ok
                ? $"ok:{trace.Kind}:{trace.Op}:{trace.Mode}:{_version}"
                : $"fail:{trace.Kind}:{trace.Op}:{trace.Stage}:{error!.Code}:{_version}";

            lock (Gate)
            {
                var state = LoadState();
                if (state.Sent.Any(e => e.Sig == sig) || state.Pending.Any(e => e.Sig == sig))
                {
                    Info("auto report: already reported, not sending again");
                    return;
                }
                if (state.Sent.Count >= MaxDistinct) { Warn("auto report: distinct limit reached"); return; }

                var today = Today();
                int sentToday = state.Sent.Count(e => e.Day == today && e.Ok == ok);
                if (sentToday >= (ok ? MaxSuccessesADay : MaxFailuresADay)) { Warn("auto report: daily limit reached"); return; }

                state.Pending.Add(new QueuedReport
                {
                    Sig = sig,
                    Ok = ok,
                    Kind = ok ? "success" : "failure",
                    Summary = Summary(trace, error),
                    Log = Tail(ok ? 20 : 80),
                    At = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ"),
                });
                while (state.Pending.Count > MaxPending) state.Pending.RemoveAt(0);
                SaveState(state);
                Info($"auto report: {(ok ? "success" : "failure")} queued");
            }

            _ = FlushAsync();
        }
        catch (Exception e) { Warn("auto report: " + e.Message); }
    }

    /// <summary>Sends whatever is queued, oldest first, and stops at the first one that will not go.</summary>
    public static async Task FlushAsync()
    {
        lock (Gate)
        {
            if (_sending) return;
            _sending = true;
        }

        try
        {
            var state = LoadState();
            if (!string.IsNullOrEmpty(state.QuietUntil) &&
                DateTime.TryParse(state.QuietUntil, null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var quiet) &&
                DateTime.UtcNow < quiet)
                return;

            foreach (var queued in state.Pending.ToList())
            {
                var result = await PostAsync(queued);

                var now = LoadState();
                if (result.Ok)
                {
                    now.Pending.RemoveAll(x => x.Sig == queued.Sig);
                    now.Sent.Add(new SentReport { Sig = queued.Sig, Ok = queued.Ok, Day = Today(), Number = result.Number });
                    SaveState(now);
                    Info("auto report sent, issue " + result.Number);
                    continue;
                }

                if (result.Status == 429)
                {
                    var wait = Math.Clamp(result.Retry, 3600, 86400);
                    now.QuietUntil = DateTime.UtcNow.AddSeconds(wait).ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
                    SaveState(now);
                    Warn("auto report: server asked to slow down");
                    return;
                }

                Warn($"auto report: not sent ({(result.Status != 0 ? result.Status.ToString() : result.Error ?? "error")}), stays queued");
                return;
            }
        }
        finally
        {
            lock (Gate) { _sending = false; }
        }
    }

    private static async Task<(bool Ok, int Status, long Number, int Retry, string? Error)> PostAsync(QueuedReport report)
    {
        var key = ReportKeyValue.Key;
        if (string.IsNullOrEmpty(key)) return (false, 0, 0, 0, "no_key");

        try
        {
            var payload = JsonSerializer.Serialize(new
            {
                app = "project-archiver",
                appVersion = _version,
                hubVersion = "",
                os = $"{RuntimeInformation.OSDescription} {RuntimeInformation.ProcessArchitecture}",
                kind = report.Kind,
                summary = report.Summary,
                log = report.Log,
            }, Json);

            using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint)
            {
                Content = new StringContent(payload, new UTF8Encoding(false), "application/json"),
            };
            request.Headers.TryAddWithoutValidation("x-report-key", key);
            request.Headers.TryAddWithoutValidation("user-agent", "ProjectArchiver-Windows");

            using var response = await Http.SendAsync(request);
            var body = await response.Content.ReadAsStringAsync();

            long number = 0;
            bool accepted = false;
            try
            {
                using var doc = JsonDocument.Parse(body);
                accepted = doc.RootElement.TryGetProperty("ok", out var okEl) && okEl.ValueKind == JsonValueKind.True;
                if (doc.RootElement.TryGetProperty("number", out var numEl) && numEl.ValueKind == JsonValueKind.Number)
                    number = numEl.GetInt64();
            }
            catch { /* an answer that is not JSON is a refusal */ }

            int retry = 0;
            if (response.Headers.TryGetValues("retry-after", out var values) &&
                int.TryParse(values.FirstOrDefault(), out var parsed))
                retry = parsed;

            int status = (int)response.StatusCode;
            return (status < 300 && accepted, status, number, retry, null);
        }
        catch (Exception e)
        {
            return (false, 0, 0, 0, e.GetType().Name);
        }
    }
}

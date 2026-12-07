using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace MatboHub.Services;

public enum LogReportOutcome
{
    /// <summary>The Worker took it and GitHub has an issue.</summary>
    Sent,

    /// <summary>The Worker was not reachable, so the pre-filled new-issue page was opened.</summary>
    BrowserOpened,

    /// <summary>Too long even for the browser link: the text is on the clipboard and the link is shown.</summary>
    ClipboardOnly,

    Failed
}

public sealed class LogReportResult
{
    public LogReportOutcome Outcome { get; init; } = LogReportOutcome.Failed;

    /// <summary>Short human text: the issue number, or why it did not go.</summary>
    public string Message { get; init; } = "";

    public string IssueUrl { get; init; } = "";

    /// <summary>The report as text, for the clipboard.</summary>
    public string Text { get; init; } = "";

    /// <summary>The pre-filled link, shown when it could not be opened or was too long.</summary>
    public string Url { get; init; } = "";
}

/// <summary>
/// One POST to the Worker, as it came back. The status matters to the automatic path: 429 is
/// the server asking everyone to slow down, and anything else is either done or worth a retry.
/// </summary>
public sealed class LogReportAttempt
{
    public bool Ok { get; init; }

    /// <summary>The HTTP status, or 0 when the server was never reached.</summary>
    public int Status { get; init; }

    /// <summary>What the server asked to wait, in seconds. Zero when it did not say.</summary>
    public int RetryAfterSeconds { get; init; }

    public int Number { get; init; }

    public string IssueUrl { get; init; } = "";

    /// <summary>Short text for the log: the issue number, or why it did not go.</summary>
    public string Message { get; init; } = "";
}

/// <summary>
/// One click on the report button: the log goes to the Worker, the Worker opens an issue in
/// the logs repository. If the Worker is unreachable the pre-filled GitHub page opens instead,
/// and if the text does not fit in a URL it goes to the clipboard. The button never does nothing.
///
/// What is sent is the summary and the log tail only: no machine name, no user name, no
/// fingerprint, and the user's own folder is written as %USERPROFILE%.
/// </summary>
public static class LogReport
{
    /// <summary>
    /// The key the Worker checks on a report. It is not written here: it comes from the
    /// REPORT_KEY Actions secret, written into ReportKey.g.cs at build time, so the value
    /// never sits in a public repository or in a log.
    /// </summary>
    private static string ReportKey => ReportKeyStore.Key;

    /// <summary>
    /// Baked in so the button works with no setup. Empty means the server path is off and the
    /// browser path is used. This is the Worker in the account's own workers.dev name; a value
    /// in settings.json wins over it, so a broken endpoint can be fixed without shipping a build.
    /// </summary>
    public const string DefaultEndpoint = "https://matbo-hub-logs.magdy-matbouly.workers.dev";

    /// <summary>Kept well under what browsers and GitHub take, so nothing is cut silently.</summary>
    public const int MaxUrlLength = 7000;

    private const string IssuesNewUrl = "https://github.com/magdy111/appshub-logs/issues/new";

    private const int LogLines = 400;

    public static string Endpoint()
    {
        try
        {
            var saved = SettingsStore.Load().LogEndpoint;
            if (!string.IsNullOrWhiteSpace(saved)) return saved.Trim();
        }
        catch (Exception ex)
        {
            Log.Warn($"Report: settings could not be read for the endpoint ({ex.Message})");
        }

        return DefaultEndpoint;
    }

    public static async Task<LogReportResult> SendAsync(string appId, string appName)
    {
        var appVersion = Version(appId);
        var title = $"Report from {appName} {appVersion}";
        var summary = Summary(appId, appName, appVersion);
        var log = Tail(LogLines);

        var endpoint = Endpoint();
        if (endpoint.Length > 0)
        {
            var attempt = await PostAsync(endpoint, appId, appVersion, "log", title, summary, log).ConfigureAwait(false);
            if (attempt.Ok)
            {
                return new LogReportResult
                {
                    Outcome = LogReportOutcome.Sent,
                    Message = attempt.Number > 0 ? $"#{attempt.Number}" : "sent",
                    IssueUrl = attempt.IssueUrl
                };
            }
        }
        else
        {
            Log.Info("Report: no endpoint set, going to the browser");
        }

        return Fallback(title, summary, log);
    }

    /// <summary>
    /// The server only, for the automatic path: no browser, no clipboard, nothing on screen and
    /// nothing that waits for a person. The status comes back so the caller can tell "the
    /// machine is offline, keep it for later" from "the server asked to slow down".
    /// </summary>
    public static async Task<LogReportAttempt> PostOnlyAsync(string appId, string appVersion, string kind,
        string summary, string log)
    {
        var endpoint = Endpoint();
        if (endpoint.Length == 0)
        {
            return new LogReportAttempt { Message = "no endpoint is set" };
        }

        var title = $"Report from {appId} {appVersion}";
        return await PostAsync(endpoint, appId, appVersion, kind, title, summary, log).ConfigureAwait(false);
    }

    private static async Task<LogReportAttempt> PostAsync(string endpoint, string appId, string appVersion,
        string kind, string title, string summary, string log)
    {
        try
        {
            // Everything that leaves the machine goes through the same cleaner, whichever
            // caller built it, so one new log line cannot carry a name out.
            var payload = JsonSerializer.Serialize(new Payload
            {
                app = Sanitise(appId),
                appVersion = Sanitise(appVersion),
                hubVersion = Sanitise(HubVersion()),
                os = Sanitise($"{Environment.OSVersion.VersionString} ({System.Runtime.InteropServices.RuntimeInformation.OSArchitecture})"),
                kind = Sanitise(kind),
                summary = Sanitise(summary),
                log = Sanitise(log)
            });

            // A build nobody gave a key to cannot upload. Say so and stop, rather than posting
            // with an empty header and leaving the refusal to be guessed at from a status code.
            if (string.IsNullOrWhiteSpace(ReportKey))
            {
                Log.Warn("Report: this build has no report key, so nothing was uploaded");
                return new LogReportAttempt { Message = "no report key" };
            }

            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            };
            request.Headers.TryAddWithoutValidation("x-report-key", ReportKey);
            request.Headers.TryAddWithoutValidation("user-agent", "MatboHub-Windows");
            // A start that failed is always sent as a private report, whatever the machine check says:
            // a Hub that cannot open is the machine we most need to hear from. The text goes through
            // the same cleaner as every other report.
            if (BuildInfo.IsPublic && !string.Equals(kind, "startup", StringComparison.OrdinalIgnoreCase))
            {
                // The public build is stored by the Worker, not turned into a GitHub issue. The
                // device id is a random number made on this machine: it names nobody.
                request.Headers.TryAddWithoutValidation("x-report-channel", "public");
                request.Headers.TryAddWithoutValidation("x-device-id", DeviceId());
            }

            using var response = await client.SendAsync(request, CancellationToken.None).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

            var status = (int)response.StatusCode;
            var retryAfter = response.Headers.RetryAfter?.Delta is { } delta
                ? (int)delta.TotalSeconds
                : 0;

            if (!response.IsSuccessStatusCode)
            {
                Log.Warn($"Report: the server answered {status} {Shorten(body, 160)}");
                return new LogReportAttempt
                {
                    Status = status,
                    RetryAfterSeconds = retryAfter,
                    Message = $"the server answered {status}"
                };
            }

            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            if (root.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.True)
            {
                var url = root.TryGetProperty("url", out var u) && u.ValueKind == JsonValueKind.String
                    ? u.GetString() ?? ""
                    : "";
                var number = root.TryGetProperty("number", out var n) && n.ValueKind == JsonValueKind.Number
                    ? n.GetInt32()
                    : 0;

                Log.Info($"Report: sent to the server, issue {number}");
                return new LogReportAttempt
                {
                    Ok = true,
                    Status = status,
                    Number = number,
                    IssueUrl = url,
                    Message = number > 0 ? $"#{number}" : "sent"
                };
            }

            Log.Warn("Report: the server answered without ok");
            return new LogReportAttempt { Status = status, Message = "the server answered without ok" };
        }
        catch (Exception ex)
        {
            Log.Warn($"Report: the server could not be reached ({ex.GetType().Name}: {ex.Message})");
            return new LogReportAttempt { Message = $"{ex.GetType().Name}: {ex.Message}" };
        }
    }

    /// <summary>
    /// The old path, kept as the safety net: trim the log in steps until the link fits, and when
    /// nothing fits, hand back the text for the clipboard instead of a link that would be cut.
    /// </summary>
    private static LogReportResult Fallback(string title, string summary, string log)
    {
        title = Sanitise(title);
        summary = Sanitise(summary);
        log = Sanitise(log);
        int[] budgets = { int.MaxValue, 4000, 2000, 1000, 400, 0 };
        var lastText = "";
        var lastUrl = "";

        foreach (var budget in budgets)
        {
            var kept = budget == int.MaxValue ? log : TrimTo(log, budget);
            var text = Compose(summary, kept, log);
            var url = BuildUrl(title, text);

            lastText = text;
            lastUrl = url;

            if (url.Length > MaxUrlLength) continue;

            try
            {
                Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
                Log.Info($"Report: opened in the browser ({url.Length} characters)");
                return new LogReportResult
                {
                    Outcome = LogReportOutcome.BrowserOpened,
                    Text = text,
                    Url = url
                };
            }
            catch (Exception ex)
            {
                Log.Warn($"Report: the browser could not be opened ({ex.Message})");
                return new LogReportResult
                {
                    Outcome = LogReportOutcome.ClipboardOnly,
                    Message = ex.Message,
                    Text = text,
                    Url = url
                };
            }
        }

        Log.Warn($"Report: too long for a link even after trimming ({lastUrl.Length} characters)");
        return new LogReportResult
        {
            Outcome = LogReportOutcome.ClipboardOnly,
            Text = lastText,
            Url = lastUrl
        };
    }

    private static string Compose(string summary, string keptLog, string fullLog)
    {
        var text = new StringBuilder();
        text.AppendLine(summary);
        text.AppendLine();
        text.AppendLine("Log:");
        if (string.IsNullOrWhiteSpace(keptLog))
        {
            text.AppendLine(fullLog.Length == 0 ? "(the log is empty)" : "(the log was too long to attach)");
        }
        else
        {
            text.AppendLine(keptLog);
        }

        return text.ToString();
    }

    private static string TrimTo(string log, int budget)
    {
        if (budget <= 0) return "";
        if (log.Length <= budget) return log;

        var start = log.Length - budget;
        var newline = log.IndexOf('\n', start);
        if (newline >= 0 && newline + 1 < log.Length) start = newline + 1;

        var omitted = 0;
        for (var i = 0; i < start; i++)
        {
            if (log[i] == '\n') omitted++;
        }

        return $"(the first {omitted} lines were left out to fit)\n" + log.Substring(start);
    }

    private static string BuildUrl(string title, string body) =>
        $"{IssuesNewUrl}?title={Uri.EscapeDataString(title)}&body={Uri.EscapeDataString(body)}";

    /// <summary>The block the button sends, reused by a report that goes by itself.</summary>
    internal static string SummaryBlock(string appId, string appName) => Summary(appId, appName, Version(appId));

    internal static string HubVersionText() => HubVersion();

    internal static string AppVersionText(string appId) => Version(appId);

    /// <summary>The log tail as it would be sent, already cleaned.</summary>
    internal static string TailForReport() => Tail(LogLines);

    private static string? _deviceId;

    /// <summary>A random id made once and kept in the data folder. It carries no name and no hardware.</summary>
    private static string DeviceId()
    {
        if (_deviceId is not null) return _deviceId;

        try
        {
            var file = System.IO.Path.Combine(Log.DataDirectory, "device.id");
            if (System.IO.File.Exists(file))
            {
                var have = System.IO.File.ReadAllText(file).Trim();
                if (have.Length >= 16) return _deviceId = have;
            }

            var made = Guid.NewGuid().ToString("N");
            System.IO.Directory.CreateDirectory(Log.DataDirectory);
            System.IO.File.WriteAllText(file, made);
            return _deviceId = made;
        }
        catch (Exception)
        {
            return _deviceId = Guid.NewGuid().ToString("N");
        }
    }

    /// <summary>Takes the user's folder, the machine name and any token out of a piece of text.</summary>
    internal static string Sanitise(string text) => SanitiseText(text);

    private static string Summary(string appId, string appName, string appVersion)
    {
        var installed = InstallService.CurrentVersion(appId);
        var text = new StringBuilder();
        text.AppendLine($"MatboHub report - {appName}");
        text.AppendLine($"App: {appName} ({appId}) {appVersion}");
        text.AppendLine($"Hub version: {HubVersion()}");
        text.AppendLine($"App on disk: {(string.IsNullOrEmpty(installed) ? "not installed" : installed)}");
        text.AppendLine($"Windows: {Environment.OSVersion.VersionString} (build {Environment.OSVersion.Version.Build})");
        text.AppendLine($"Architecture: {System.Runtime.InteropServices.RuntimeInformation.OSArchitecture}");
        text.AppendLine($"Language: {(Localization.IsArabic ? "ar" : "en")}");
        text.AppendLine("Data folder: %LOCALAPPDATA%\\MatboHub");
        text.AppendLine("Nothing else left this machine: no machine name, no user name.");
        return text.ToString();
    }

    private static string Version(string appId)
    {
        if (string.Equals(appId, "matbo-hub", StringComparison.OrdinalIgnoreCase)) return HubVersion();
        var installed = InstallService.CurrentVersion(appId);
        return string.IsNullOrEmpty(installed) ? "not installed" : installed;
    }

    private static string HubVersion()
    {
        try
        {
            return System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "unknown";
        }
        catch (Exception)
        {
            return "unknown";
        }
    }

    /// <summary>The last lines of the log, with the user's own paths taken out.</summary>
    private static string Tail(int lines)
    {
        try
        {
            if (!File.Exists(Log.LogFile)) return "";

            using var stream = new FileStream(Log.LogFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream);
            var kept = new Queue<string>(lines);
            while (reader.ReadLine() is { } line)
            {
                if (kept.Count == lines) kept.Dequeue();
                kept.Enqueue(line);
            }

            return Sanitise(string.Join(Environment.NewLine, kept));
        }
        catch (Exception ex)
        {
            Log.Warn($"Report: the log could not be read ({ex.Message})");
            return "";
        }
    }

    // A Windows account looks like NAME\\user. After the machine name is swapped for <pc> it is
    // <pc>\\user; on a domain it is an upper-case domain, then a backslash and the account.
    // Registry hives are left alone so a log line about HKCU stays readable.
    private static readonly Regex AccountPattern = new(
        @"(?:<pc>|(?<![\w\\])(?!HK(?:CU|LM|CR|U|CC)\\)[A-Z][A-Z0-9-]{2,14})\\(?:<user>|[^\s\\""'<>|:*?/\])]{1,64})",
        RegexOptions.Compiled);

    private static readonly Regex EmailPattern = new(
        @"[A-Za-z0-9._%+-]+@[A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)+",
        RegexOptions.Compiled);

    private static string SanitiseText(string text)
    {
        if (string.IsNullOrEmpty(text)) return "";

        try
        {
            var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (profile.Length > 3) text = text.Replace(profile, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);

            var machine = Environment.MachineName;
            if (machine.Length > 2) text = text.Replace(machine, "<pc>", StringComparison.OrdinalIgnoreCase);

            var domain = Environment.UserDomainName;
            if (!string.IsNullOrWhiteSpace(domain) && domain.Length > 2)
            {
                text = text.Replace(domain, "<pc>", StringComparison.OrdinalIgnoreCase);
            }

            // The Windows account name, wherever it turns up, whatever line printed it.
            var user = Environment.UserName;
            if (!string.IsNullOrWhiteSpace(user) && user.Length > 1)
            {
                text = Regex.Replace(text, @"(?<!\w)" + Regex.Escape(user) + @"(?!\w)", "<user>", RegexOptions.IgnoreCase);
            }
        }
        catch (Exception)
        {
            // a missing profile path is not worth failing the report over
        }

        text = text.Replace(Log.DataDirectory, "%LOCALAPPDATA%\\MatboHub", StringComparison.OrdinalIgnoreCase);
        text = Regex.Replace(text, @"gh[pousr]_[A-Za-z0-9]{20,}", "[redacted]");
        text = Regex.Replace(text, @"github_pat_[A-Za-z0-9_]{20,}", "[redacted]");
        text = AccountPattern.Replace(text, "<account>");
        text = EmailPattern.Replace(text, "<email>");
        return text;
    }

    private static string Shorten(string text, int max)
    {
        if (string.IsNullOrEmpty(text)) return "";
        text = text.Replace('\n', ' ').Replace('\r', ' ');
        return text.Length <= max ? text : text.Substring(0, max) + "...";
    }

    private sealed class Payload
    {
        public string app { get; set; } = "";
        public string appVersion { get; set; } = "";
        public string hubVersion { get; set; } = "";
        public string os { get; set; } = "";
        public string kind { get; set; } = "log";
        public string summary { get; set; } = "";
        public string log { get; set; } = "";
    }
}

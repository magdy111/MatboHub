using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using MatboHub.Models;
using Microsoft.Win32;

namespace MatboHub.Services;

/// <summary>
/// One report a person asks for, built here on the machine and sent once.
///
/// It is the tail of every app's own log, the facts about the system and the build that are
/// needed to read a failure, and the crash file if there is one. Nothing is read about any
/// other program: no process list, no window titles, no clipboard, no usage history. Every
/// line goes through the same cleaner the automatic reports use, so the account name, the
/// machine name and the user's folder never leave.
///
/// The person sees <see cref="Included"/> before anything is sent, and cancelling sends nothing.
/// </summary>
public sealed class FullReportBundle
{
    /// <summary>What the report carries, one short line each, for the screen that asks first.</summary>
    public List<string> Included { get; init; } = new();

    /// <summary>The part that becomes the issue's body: the facts and the log tails.</summary>
    public string Body { get; init; } = "";

    /// <summary>The short text the server stores as the summary.</summary>
    public string Summary { get; init; } = "";

    public int Characters => Body.Length + Summary.Length;
}

public static class FullReport
{
    /// <summary>The server keeps the summary under 2000 characters and the log under 24000.</summary>
    private const int MaxSummary = 1900;

    private const int MaxBody = 23000;

    /// <summary>How much of each log is worth sending: the end of it is where the failure is.</summary>
    private const int HubLines = 120;

    private const int AppLines = 60;

    private const int CrashLines = 60;

    /// <summary>
    /// Builds the report. Reads only: nothing is written, nothing is sent, and the caller
    /// decides afterwards whether it goes.
    /// </summary>
    public static FullReportBundle Build()
    {
        var included = new List<string>();
        var body = new StringBuilder();

        body.AppendLine("Full report from MatboHub " + LogReport.HubVersionText());
        body.AppendLine();
        body.Append(Facts(included));
        body.AppendLine();

        var tails = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var source in Sources())
        {
            var text = Tail(source.Path, source.Lines);
            tails[source.Label] = text;
            if (text.Length == 0) continue;

            included.Add(source.Label + " - " + Count(text) + " lines");
            body.AppendLine("--- " + source.Label + " ---");
            body.AppendLine(text);
            body.AppendLine();
        }

        var numbers = Hardware.Performance(
            tails.TryGetValue("Hub log", out var hubLog) ? hubLog : "",
            tails.TryGetValue("Transfer log", out var transferLog) ? transferLog : "");
        if (numbers.Count > 0)
        {
            body.AppendLine("--- the app's own numbers ---");
            foreach (var line in numbers) body.AppendLine(line);
            body.AppendLine();
            included.Add("The app's own numbers (frame time, transfer speed)");
        }

        var crash = Tail(Log.StartupErrorFile, CrashLines);
        if (crash.Length > 0)
        {
            included.Add("The crash file - " + Count(crash) + " lines");
            body.AppendLine("--- crash file (startup-error.txt) ---");
            body.AppendLine(crash);
            body.AppendLine();
        }

        var full = LogReport.Sanitise(body.ToString());
        if (full.Length > MaxBody)
        {
            // The end of the report is the newest part of the last log, so it is what is kept.
            full = "(the start of the report was left out to fit)" + Environment.NewLine +
                   full.Substring(full.Length - MaxBody);
        }

        var summary = LogReport.Sanitise(
            "Report asked for in Settings. " + included.Count + " part(s): " + string.Join(", ", included));
        if (summary.Length > MaxSummary) summary = summary.Substring(0, MaxSummary);

        return new FullReportBundle { Body = full, Summary = summary, Included = included };
    }

    /// <summary>
    /// Sends the report on the private channel: one issue in the logs repository, which is
    /// the receipt. There is no code and no upload; the worker's own limits decide.
    /// </summary>
    public static Task<LogReportAttempt> SendAsync(FullReportBundle report) =>
        LogReport.PostOnlyAsync("matbo-hub", LogReport.HubVersionText(), "full", report.Summary, report.Body);

    /// <summary>The system and build facts that decide how a failure should be read.</summary>
    private static string Facts(List<string> included)
    {
        var text = new StringBuilder();

        text.AppendLine("Windows: " + Environment.OSVersion.VersionString +
                        " (build " + Environment.OSVersion.Version.Build + ")");
        text.AppendLine("Architecture: " + RuntimeInformation.OSArchitecture);
        text.AppendLine(".NET: " + RuntimeInformation.FrameworkDescription);
        text.AppendLine("Windows App SDK: " + WinAppSdkVersion());
        text.AppendLine("Language: " + (Localization.IsArabic ? "ar" : "en"));

        var gpu = Gpu();
        if (gpu.Length > 0) text.AppendLine("GPU: " + gpu);

        text.AppendLine("Apps on disk: " + InstalledVersions());

        var settings = Settings();
        if (settings.Length > 0) text.AppendLine("Settings: " + settings);

        var hardware = Hardware.Lines();
        if (hardware.Count > 0)
        {
            text.AppendLine();
            text.AppendLine("Hardware:");
            foreach (var line in hardware) text.AppendLine(line);
        }

        included.Add("Windows, .NET and Windows App SDK versions");
        included.Add("The processor, memory, graphics adapter and driver, board and BIOS, disks, display and whether this is a virtual machine");
        included.Add("The version of every app installed on this machine");
        included.Add("The settings that change how the Hub behaves");

        return text.ToString();
    }

    private static string WinAppSdkVersion()
    {
        try
        {
            var version = typeof(Microsoft.UI.Xaml.Application).Assembly.GetName().Version;
            return version?.ToString() ?? "unknown";
        }
        catch (Exception)
        {
            return "unknown";
        }
    }

    /// <summary>The display adapter and its driver, read from the display class in the registry.</summary>
    private static string Gpu()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}\0000");
            if (key is null) return "";

            var name = key.GetValue("DriverDesc") as string ?? "";
            var version = key.GetValue("DriverVersion") as string ?? "";
            if (name.Length == 0) return "";

            return version.Length == 0 ? name : name + " (driver " + version + ")";
        }
        catch (Exception)
        {
            return "";
        }
    }

    private static string InstalledVersions()
    {
        var parts = new List<string>();
        try
        {
            foreach (var entry in AppRegistry.All)
            {
                var version = InstallService.CurrentVersion(entry.Id);
                parts.Add(entry.Id + " " + (string.IsNullOrEmpty(version) ? "not installed" : version));
            }
        }
        catch (Exception ex)
        {
            return "could not be read (" + ex.GetType().Name + ")";
        }

        return parts.Count == 0 ? "none" : string.Join(", ", parts);
    }

    /// <summary>Only the switches that change what the Hub does, never anything typed into it.</summary>
    private static string Settings()
    {
        try
        {
            var settings = SettingsStore.Load();
            var parts = new List<string>
            {
                "channel " + (string.IsNullOrWhiteSpace(settings.Channel) ? "stable" : settings.Channel),
                "auto report " + (settings.AutoReport ? "on" : "off"),
                "automatic install " + (settings.AutoUpdate ? "on" : "off")
            };

            return string.Join(", ", parts);
        }
        catch (Exception)
        {
            return "";
        }
    }

    /// <summary>
    /// Every app's own log, from the folder they all write to (Documents\Instinct Logs). A build
    /// that still writes in the app's own folder is read from there when that file is the newer
    /// one, so a report carries the log whichever version wrote it.
    /// </summary>
    private static IEnumerable<(string Label, string Path, int Lines)> Sources()
    {
        var shared = Log.SharedDirectory;
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        yield return ("Hub log", Log.LogFile, HubLines);
        yield return ("Transfer log", Newest(Path.Combine(shared, "transfer.log"), Path.Combine(local, "Teleport", "logs", "transfer.log")), AppLines);
        yield return ("Project Archiver log", Newest(Path.Combine(shared, "archiver.log"), Path.Combine(local, "ProjectArchiver", "logs", "archiver.log")), AppLines);
        yield return ("Video Assets log", Newest(Path.Combine(shared, "video-assets.log"), Path.Combine(local, "VideoAssets", "logs", "video-assets.log")), AppLines);
    }

    /// <summary>The shared folder's copy, unless the app's own folder holds a newer one.</summary>
    private static string Newest(string shared, string own)
    {
        try
        {
            if (File.Exists(shared) && File.Exists(own))
            {
                return File.GetLastWriteTimeUtc(shared) >= File.GetLastWriteTimeUtc(own) ? shared : own;
            }
        }
        catch (Exception)
        {
            // whichever exists
        }

        return File.Exists(shared) ? shared : own;
    }

    /// <summary>The last lines of a file, already cleaned. A missing file is not a failure.</summary>
    private static string Tail(string path, int lines)
    {
        try
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return "";

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream);
            var kept = new Queue<string>(lines);
            while (reader.ReadLine() is { } line)
            {
                if (kept.Count == lines) kept.Dequeue();
                kept.Enqueue(line);
            }

            return LogReport.Sanitise(string.Join(Environment.NewLine, kept));
        }
        catch (Exception)
        {
            return "";
        }
    }

    private static int Count(string text) => text.Split('\n').Length;
}

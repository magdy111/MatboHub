using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace MatboHub.Services;

/// <summary>
/// The one log file a person asks for: every app's own log, in one file, in the folder they all
/// write to (Documents\Instinct Logs). Nothing is sent anywhere and nothing is uploaded: the file
/// stays on the machine and the folder opens on it, so it can be read, kept, or handed over as it
/// is. This is the whole log, not the tail a report carries, because the person asking for it is
/// the one who owns it.
/// </summary>
public static class LogBundle
{
    /// <summary>Each app rotates its own log far below this; the cap is only so a runaway file cannot fill the disk.</summary>
    private const long MaxBytes = 24L * 1024 * 1024;

    public sealed class Result
    {
        public string FilePath { get; init; } = "";

        /// <summary>One line per log that went in, for the screen that says what was written.</summary>
        public List<string> Parts { get; init; } = new();

        public long Bytes { get; init; }
    }

    public static Result Save()
    {
        var at = DateTime.Now;
        var folder = Log.SharedDirectory;
        Directory.CreateDirectory(folder);
        var file = System.IO.Path.Combine(folder, "Instinct logs " + at.ToString("yyyy-MM-dd HH-mm-ss") + ".log");

        var parts = new List<string>();
        var text = new StringBuilder();
        text.AppendLine("Instinct logs - " + at.ToString("yyyy-MM-dd HH:mm:ss"));
        text.AppendLine("Hub: " + Version() + "   Windows: " + Environment.OSVersion.VersionString);
        text.AppendLine("Every app's own log, as it was written on this machine. Nothing here has been sent anywhere.");
        text.AppendLine();

        long written = 0;
        foreach (var source in Sources())
        {
            text.AppendLine("===== " + source.Label + " =====");

            if (!File.Exists(source.File))
            {
                text.AppendLine("(no log: the app has not run on this machine yet)");
                text.AppendLine();
                continue;
            }

            try
            {
                var body = Read(source.File, MaxBytes - written);
                written += body.Length;
                text.Append(body);
                if (body.Length > 0 && !body.EndsWith("\n", StringComparison.Ordinal)) text.AppendLine();
                parts.Add(source.Label + " - " + body.Length.ToString("N0") + " characters");
            }
            catch (Exception ex)
            {
                text.AppendLine("(this log could not be read: " + ex.GetType().Name + ")");
                Log.Warn("Log file: one app's log could not be read (" + ex.GetType().Name + ")");
            }

            text.AppendLine();
        }

        File.WriteAllText(file, text.ToString(), new UTF8Encoding(false));
        var bytes = new FileInfo(file).Length;
        Log.Info("Log file: wrote " + parts.Count + " app log(s) into one file in the shared folder, " + bytes.ToString("N0") + " bytes");
        return new Result { FilePath = file, Parts = parts, Bytes = bytes };
    }

    /// <summary>Shows the file in Explorer, selected, so it cannot be missed in a full folder.</summary>
    public static void ShowInFolder(string file)
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + file + "\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Warn("Log file: the folder could not be opened (" + ex.Message + ")");
        }
    }

    /// <summary>
    /// Every app's log: the four in the family by name, and anything else already in the shared
    /// folder, so an app added later is picked up without this list being changed. A version of
    /// an app that still writes in its own folder is read from there when that file is newer.
    /// </summary>
    private static IEnumerable<(string Label, string File)> Sources()
    {
        var shared = Log.SharedDirectory;
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var known = new (string Label, string Shared, string Own)[]
        {
            ("MatboHub", Log.LogFile, System.IO.Path.Combine(local, "MatboHub", "logs", "hub.log")),
            ("Transfer", System.IO.Path.Combine(shared, "transfer.log"), System.IO.Path.Combine(local, "Teleport", "logs", "transfer.log")),
            ("Project Archiver", System.IO.Path.Combine(shared, "archiver.log"), System.IO.Path.Combine(local, "ProjectArchiver", "logs", "archiver.log")),
            ("Video Assets", System.IO.Path.Combine(shared, "video-assets.log"), System.IO.Path.Combine(local, "VideoAssets", "logs", "video-assets.log"))
        };

        foreach (var item in known)
        {
            var file = Newest(item.Shared, item.Own);
            if (!seen.Add(System.IO.Path.GetFullPath(file))) continue;
            yield return (item.Label, file);
        }

        string[] extra;
        try { extra = Directory.GetFiles(shared, "*.log"); }
        catch { extra = Array.Empty<string>(); }

        Array.Sort(extra, StringComparer.OrdinalIgnoreCase);
        foreach (var file in extra)
        {
            var name = System.IO.Path.GetFileName(file);
            if (name.StartsWith("Instinct logs ", StringComparison.OrdinalIgnoreCase)) continue;
            if (!seen.Add(System.IO.Path.GetFullPath(file))) continue;
            yield return (System.IO.Path.GetFileNameWithoutExtension(name), file);
        }
    }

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
            // fall through to whichever exists
        }

        return File.Exists(shared) ? shared : own;
    }

    /// <summary>The whole log, or its end when it is longer than what is left of the cap.</summary>
    private static string Read(string file, long room)
    {
        if (room <= 0) return "(left out: the file was already full)" + Environment.NewLine;

        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream);

        var text = reader.ReadToEnd();
        if (text.Length <= room) return text;

        var kept = text.Substring(text.Length - (int)room);
        return "(the start of this log was left out to keep the file under " + (MaxBytes / (1024 * 1024)) + " MB)" +
               Environment.NewLine + kept;
    }

    private static string Version()
    {
        try { return System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "unknown"; }
        catch (Exception) { return "unknown"; }
    }
}

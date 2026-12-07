using System;
using System.IO;
using System.Text.Json;

namespace MatboHub.Services;

/// <summary>
/// The marker that makes a failed update recoverable. The installer writes it before it
/// finishes, the new copy deletes it once its window is up, and the copy that started the
/// new one waits for it to disappear. A marker still there means the new version never
/// made it, and the version that was running stays current.
/// </summary>
public static class HealthWatch
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    // The marker logic lives in PendingMarker, where it can be tested without the interface.
    // These stay as the names the rest of the Hub already calls.

    public static void Write(string id, string version, string previousVersion) =>
        PendingMarker.Write(id, version, previousVersion);

    /// <summary>The Hub's own marker: an update of the Hub waiting to prove it started.</summary>
    public static PendingMarker.Pending? Read() => PendingMarker.Read(PendingMarker.HubId);

    public static PendingMarker.Pending? Read(string id) => PendingMarker.Read(id);

    public static void Clear() => PendingMarker.Clear(PendingMarker.HubId);

    public static void Clear(string id) => PendingMarker.Clear(id);

    private static string NoticeFile => Path.Combine(Log.DataDirectory, "notice.txt");

    /// <summary>
    /// One line left for the next start to show, used when an update had to be put back.
    /// A plain file, so the copy that writes it needs no window and no elevation.
    /// </summary>
    /// <summary>
    /// A notice kept for the next launch. It is stored as the key and its arguments, never as a
    /// finished sentence, so it comes out in whatever language the app is in when it is read
    /// rather than the one it happened to be in when it was written.
    /// </summary>
    public sealed class Notice
    {
        public string Key { get; set; } = "";
        public string[] Args { get; set; } = Array.Empty<string>();
    }

    public static void WriteNotice(string key, params string[] args)
    {
        try
        {
            Directory.CreateDirectory(Log.DataDirectory);
            File.WriteAllText(NoticeFile, JsonSerializer.Serialize(new Notice { Key = key, Args = args }, Options));
            Log.Info($"Health: notice written: {key} ({string.Join(", ", args)})");
        }
        catch (Exception ex)
        {
            Log.Warn($"Health: the notice could not be written ({ex.Message})");
        }
    }

    public static string ReadNotice()
    {
        try
        {
            if (!File.Exists(NoticeFile)) return "";

            var raw = File.ReadAllText(NoticeFile).Trim();
            if (raw.Length == 0) return "";

            Notice? notice = null;
            try
            {
                notice = JsonSerializer.Deserialize<Notice>(raw, Options);
            }
            catch (JsonException)
            {
                // A file from an older build held the finished sentence; show it as it is.
            }

            if (notice is null || string.IsNullOrEmpty(notice.Key)) return raw;

            var text = Localization.T(notice.Key);
            return notice.Args.Length == 0 ? text : string.Format(text, notice.Args);
        }
        catch (Exception)
        {
            return "";
        }
    }

    public static void ClearNotice()
    {
        try
        {
            if (File.Exists(NoticeFile)) File.Delete(NoticeFile);
        }
        catch (Exception ex)
        {
            Log.Warn($"Health: the notice could not be cleared ({ex.Message})");
        }
    }

    /// <summary>The version a pending update was coming from, for the start-up cleanup to keep.</summary>
    public static string PreviousVersionFor(string id) => PendingMarker.PreviousVersionFor(id);
}

using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace MatboHub.Services;

/// <summary>
/// The safe-start marker. A small file is written before the window is opened and removed once
/// the first frame is on screen. A start that dies before that leaves the file behind, and the
/// next start reads it and draws once on the CPU instead of the GPU - without touching the
/// person's settings, so the run after it is back to normal. This is the answer to "the Hub does
/// not open any more", where the only way out used to be editing a settings file by hand.
/// </summary>
public static class SafeStart
{
    public const string MarkerName = "starting.json";

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public sealed class Marker
    {
        public string Version { get; set; } = "";
        public int Pid { get; set; }
        public DateTimeOffset At { get; set; }
    }

    public static string MarkerPath => Path.Combine(Log.DataDirectory, MarkerName);

    /// <summary>
    /// True for this run only, when the start before it never reached its first frame. The page
    /// and the settings are not changed: the web view is created without the GPU for this run.
    /// </summary>
    public static bool SoftwareThisRun { get; private set; }

    /// <summary>
    /// Reads what the last start left, then writes this start's own marker. Call it once, before
    /// the window exists.
    /// </summary>
    public static void Begin(string version)
    {
        var previous = Read();
        SoftwareThisRun = SafeStartRules.Decide(
            previous is not null,
            previous is not null && IsAlive(previous.Pid),
            previous is null ? 0 : (DateTimeOffset.Now - previous.At).TotalSeconds);

        if (SoftwareThisRun)
        {
            Log.Warn($"Safe start: the run before this one never reached its first frame " +
                     $"(marker from {previous?.Version} at {previous?.At:HH:mm:ss}); drawing this run on the CPU");
        }

        try
        {
            Directory.CreateDirectory(Log.DataDirectory);
            var marker = new Marker
            {
                Version = version,
                Pid = Environment.ProcessId,
                At = DateTimeOffset.Now
            };
            SafeFile.WriteAll(MarkerPath, JsonSerializer.Serialize(marker, Options));
        }
        catch (Exception ex)
        {
            Log.Warn($"Safe start: the marker could not be written ({ex.Message})");
        }
    }

    /// <summary>The window has drawn its first frame: this start is not a failure, so the file goes.</summary>
    public static void Clear()
    {
        try
        {
            if (!File.Exists(MarkerPath)) return;
            File.Delete(MarkerPath);
            Log.Info("Safe start: the first frame is up, the marker is cleared");
        }
        catch (Exception ex)
        {
            Log.Warn($"Safe start: the marker could not be cleared ({ex.Message})");
        }
    }

    public static Marker? Read()
    {
        try
        {
            if (!File.Exists(MarkerPath)) return null;
            return JsonSerializer.Deserialize<Marker>(File.ReadAllText(MarkerPath), Options);
        }
        catch (Exception ex)
        {
            Log.Warn($"Safe start: the marker could not be read ({ex.Message})");
            return null;
        }
    }

    private static bool IsAlive(int pid)
    {
        if (pid <= 0) return false;
        if (pid == Environment.ProcessId) return true;

        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (Exception)
        {
            // A process this account may not look at is not evidence that it died.
            return true;
        }
    }
}

/// <summary>The decision itself, so it can be tested without a marker file or a process.</summary>
public static class SafeStartRules
{
    /// <summary>A copy that is still inside its own first minute is starting, not stuck.</summary>
    public const double StartingGraceSeconds = 60;

    public static bool Decide(bool markerExists, bool markerProcessAlive, double markerAgeSeconds)
    {
        if (!markerExists) return false;
        if (markerProcessAlive && markerAgeSeconds < StartingGraceSeconds) return false;
        return true;
    }
}

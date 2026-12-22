using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace MatboHub.Services;

public sealed class HubSettings
{
    public string PrimarySource { get; set; } = "";
    public string FallbackSource { get; set; } = "";
    public string Channel { get; set; } = "stable";
    /// <summary>Kept only so an older settings file still reads; the Hub now counts minutes.</summary>
    public int CheckIntervalHours { get; set; }

    /// <summary>How often the Hub checks in the background. One of 1, 5, 10, 30, 60.</summary>
    public int CheckIntervalMinutes { get; set; } = 5;

    /// <summary>"en" or "ar". The interface switches in place and remembers the choice.</summary>
    public string Language { get; set; } = "en";

    /// <summary>
    /// Where the report button sends its log. Empty means the address compiled into the app is
    /// used. Kept in settings so a dead endpoint can be pointed somewhere else by editing one
    /// file, without waiting for a build.
    /// </summary>
    public string LogEndpoint { get; set; } = "";

    /// <summary>
    /// The log goes to the server by itself when something fails: an app that would not install,
    /// the Hub coming down, or a new build that did not start. On unless it is switched off, and
    /// what it sends is exactly what the report button sends.
    /// </summary>
    public bool AutoReport { get; set; } = true;

    /// <summary>
    /// Updates install themselves while the Hub is idle. On unless it is switched off, and the
    /// install only ever happens when the elevated helper answers, so it never raises a prompt.
    /// </summary>
    public bool AutoUpdate { get; set; } = true;

    /// <summary>The Hub's animation, intro and transitions. On unless it is switched off.</summary>
    public bool HubAnimation { get; set; } = true;

    /// <summary>
    /// The releases the Hub already tried to install by itself, as "id@version". One download
    /// attempt per release: a release that failed is not tried again until the next one.
    /// </summary>
    public List<string> AutoAttempted { get; set; } = new();

    /// <summary>The first-run line was shown once. It never comes back, and it is also gone
    /// as soon as an app exists on the machine.</summary>
    public bool FirstRunHintSeen { get; set; }

    /// <summary>
    /// The page he chose: "dark", "light", or "tint:&lt;app&gt;:light". The colour it was made from
    /// is kept beside it, so a tint survives a launch without a network.
    /// </summary>
    public string Theme { get; set; } = "dark";
    public string ThemeSeed { get; set; } = "";

    /// <summary>The accent he picked, "#RRGGBB". Empty means the palette's own accent.</summary>
    public string Accent { get; set; } = "";

    /// <summary>Whether the chosen accent is used at all. Off leaves the palette's own colour.</summary>
    public bool AccentOn { get; set; } = true;

    /// <summary>How large the shared UI is drawn: 1 is 100%. One of the sizes the settings page offers.</summary>
    public double Zoom { get; set; } = 1.0;
    public string ThemeApp { get; set; } = "";

    /// <summary>The window comes back the size it was left, on the screen it opens on.</summary>
    public int WindowWidth { get; set; } = 1120;
    public int WindowHeight { get; set; } = 740;
    public bool WindowMaximized { get; set; }

    /// <summary>Where it was, in physical pixels, and the work area it was on.</summary>
    public int WindowX { get; set; }
    public int WindowY { get; set; }
    public string WindowScreen { get; set; } = "";

    /// <summary>The scaling the size was taken at, so it can come back the same apparent size on a
    /// screen that draws differently.</summary>
    public int WindowDpi { get; set; } = 96;
}

public static class SettingsStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private static string FilePath => Path.Combine(Log.DataDirectory, "settings.json");

    public static HubSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var json = File.ReadAllText(FilePath);
                var loaded = JsonSerializer.Deserialize<HubSettings>(json, Options);
                if (loaded is not null)
                {
                    // A file written before the interval was counted in minutes still works:
                    // its hours become minutes, and anything silly falls back to five.
                    if (loaded.CheckIntervalMinutes <= 0)
                    {
                        loaded.CheckIntervalMinutes = loaded.CheckIntervalHours > 0
                            ? loaded.CheckIntervalHours * 60
                            : 5;
                    }

                    loaded.CheckIntervalMinutes = Math.Clamp(loaded.CheckIntervalMinutes, 1, 60);
                    if (string.IsNullOrWhiteSpace(loaded.Channel)) loaded.Channel = "stable";
                    return loaded;
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error("Could not read settings, using defaults", ex);
        }
        return new HubSettings();
    }

    public static void Save(HubSettings settings)
    {
        try
        {
            // A channel is only ever what he chose. If the object being saved carries nothing, or
            // something unknown, the value on disk wins - an automatic update writing its attempt
            // counters must not put the machine back on stable as a side effect.
            if (settings.Channel is not ("beta" or "stable"))
            {
                var onDisk = Load();
                settings.Channel = onDisk.Channel is "beta" or "stable" ? onDisk.Channel : "stable";
            }

            Directory.CreateDirectory(Log.DataDirectory);
            SafeFile.WriteAll(FilePath, JsonSerializer.Serialize(settings, Options));
            Log.Info("Settings saved");
        }
        catch (Exception ex)
        {
            Log.Error("Could not save settings", ex);
        }
    }
}

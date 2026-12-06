using System;
using System.IO;
using System.Text.Json;

namespace Transfer.Services;

/// <summary>
/// What the app remembers between launches. One file, written on every change, and a file
/// that cannot be written must never take the window down with it.
/// </summary>
public sealed class AppSettings
{
    /// <summary>"ar" or "en". Arabic is the default, as the app has always opened.</summary>
    public string Language { get; set; } = "ar";

    // Window position and size, kept from the last time it was on screen.
    public int X { get; set; } = int.MinValue;
    public int Y { get; set; } = int.MinValue;
    public int Width { get; set; } = 480;
    public int Height { get; set; } = 560;

    /// <summary>The folder the last job went to, offered again next time.</summary>
    public string LastDestination { get; set; } = "";

    // The five settings, with the defaults the Electron app shipped.
    public bool LogToFile { get; set; } = true;
    public bool AutoReport { get; set; } = true;
    public bool Verify { get; set; } = true;
    public int Parallel { get; set; } = 2;
    public bool ContextMenu { get; set; }
    public bool PasteHook { get; set; } = true;

    public static string Dir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Transfer");

    static string File_ => Path.Combine(Dir, "settings.json");

    public static AppSettings Load()
    {
        try
        {
            var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(File_));
            return s ?? new AppSettings();
        }
        catch { return new AppSettings(); }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(File_, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { /* a settings file that cannot be written must not take the app down */ }
    }
}

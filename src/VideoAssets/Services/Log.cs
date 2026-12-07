using System;
using System.IO;

namespace VideoAssets.Services;

/// <summary>
/// One log file, in the folder the apps in the family share. Nothing here ever leaves the machine.
/// </summary>
public static class Log
{
    private static readonly object Gate = new();
    private static string? _path;
    private static string? _folder;

    public static string DataDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VideoAssets");

    /// <summary>
    /// Documents\Instinct Logs, the one folder every app in the family writes its log to, so the
    /// button in the Hub can put them all in one file there. The index, the notes and the
    /// favourites stay in DataDirectory; only the log moves. If that folder cannot be written to,
    /// the app's own folder is used instead, so a log is never lost to a permission problem.
    /// </summary>
    public static string LogDirectory => _folder ??= SharedDirectory();

    public static string LogFile => _path ??= Path.Combine(LogDirectory, "video-assets.log");

    private static string SharedDirectory()
    {
        try
        {
            var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (!string.IsNullOrEmpty(documents))
            {
                var shared = Path.Combine(documents, "Instinct Logs");
                Directory.CreateDirectory(shared);
                return shared;
            }
        }
        catch (Exception)
        {
            // a Documents folder that cannot be written to is not worth failing over
        }

        return Path.Combine(DataDirectory, "logs");
    }

    public static void Info(string message) => Write("INFO", message, null);

    public static void Warn(string message) => Write("WARN", message, null);

    public static void Error(string message, Exception? ex = null) => Write("ERROR", message, ex);

    public static void Fatal(string message, Exception? ex) => Write("FATAL", message, ex);

    private static void Write(string level, string message, Exception? ex)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(LogDirectory);
                var file = LogFile;
                if (File.Exists(file) && new FileInfo(file).Length > 2 * 1024 * 1024)
                {
                    var old = Path.Combine(LogDirectory, "video-assets.1.log");
                    if (File.Exists(old)) File.Delete(old);
                    File.Move(file, old);
                }

                var line = $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff} {level} {message}";
                File.AppendAllText(file, line + Environment.NewLine);
                if (ex is not null)
                {
                    File.AppendAllText(file, "    " + ex.GetType().Name + ": " + ex.Message + Environment.NewLine);
                    if (ex.StackTrace is { } stack)
                    {
                        File.AppendAllText(file, "    " + stack.Replace(Environment.NewLine, Environment.NewLine + "    ") + Environment.NewLine);
                    }
                }
            }
        }
        catch (Exception)
        {
            // a log that cannot be written is not worth taking the app down for
        }
    }
}

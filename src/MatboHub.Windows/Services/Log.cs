using System;
using System.Diagnostics;
using System.IO;

namespace MatboHub.Services;

public static class Log
{
    private static readonly object Gate = new();
    private static string? _file;

    /// <summary>
    /// Set only by the elevated install instance, to the profile of the user who asked for
    /// the install. Windows can run an elevated process under a different account when the
    /// person has to type an administrator's password, and then the default folder would be
    /// that other account's, where the Hub would never find its own state.
    /// </summary>
    public static string? DataDirectoryOverride { get; set; }

    public static string DataDirectory =>
        DataDirectoryOverride ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MatboHub");

    /// <summary>
    /// One folder for the whole family: Documents\Instinct Logs. Every app in the Hub writes its
    /// own log there, and the button in Settings puts them all in one file in the same place, so
    /// a log can be found without anyone being told a path. The Hub's own state stays in
    /// DataDirectory; only the log moves. The elevated instance keeps its log beside its own
    /// state instead, because Documents there belongs to whichever administrator Windows ran it
    /// as, which is not the person the log is about.
    /// </summary>
    public static string LogDirectory => _logDirectory ??=
        DataDirectoryOverride is not null ? Path.Combine(DataDirectoryOverride, "logs") : SharedDirectory;

    private static string? _logDirectory;
    private static string? _shared;

    /// <summary>
    /// Documents\Instinct Logs, made on first use. If that folder cannot be written to - a locked
    /// profile, a redirected Documents folder - the app's own folder is used instead, so a log is
    /// never lost to a permission problem.
    /// </summary>
    public static string SharedDirectory
    {
        get
        {
            if (_shared is not null) return _shared;

            try
            {
                var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                if (!string.IsNullOrEmpty(documents))
                {
                    var shared = Path.Combine(documents, "Instinct Logs");
                    Directory.CreateDirectory(shared);
                    return _shared = shared;
                }
            }
            catch (Exception ex)
            {
                Complain("the shared log folder could not be made", ex);
            }

            return _shared = Path.Combine(DataDirectory, "logs");
        }
    }

    public static string LogFile => Path.Combine(LogDirectory, "hub.log");

    public static string StartupErrorFile => Path.Combine(DataDirectory, "startup-error.txt");

    public static void Info(string message) => Write("INFO", message);

    public static void Warn(string message) => Write("WARN", message);

    public static void Error(string message, Exception? ex = null) =>
        Write("ERROR", ex is null ? message : $"{message} :: {Describe(ex)}");

    /// <summary>
    /// Something the app cannot recover from. Writes the log, writes a small
    /// report file that is easy to send, and shows a message box.
    /// </summary>
    public static void Fatal(string context, Exception? ex, bool showBox = true, string reportKind = "crash")
    {
        var detail = ex is null ? "" : Environment.NewLine + Describe(ex);
        Write("FATAL", context + detail);

        try
        {
            Directory.CreateDirectory(DataDirectory);
            File.AppendAllText(StartupErrorFile,
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {context}{detail}{Environment.NewLine}" +
                $"App folder: {AppContext.BaseDirectory}{Environment.NewLine}" +
                $"Log: {LogFile}{Environment.NewLine}{Environment.NewLine}");
        }
        catch
        {
            // ignore
        }

        // The report goes by itself for this one. A process on its way out cannot wait for a
        // background task, so the queue entry is written first and the send gets a short
        // deadline; anything left over goes on the next start.
        AutoReport.Failure(reportKind, "matbo-hub", context + detail, waitForSend: true);

        if (showBox)
        {
            NativeMessageBox.ShowError(
                $"{context}{Environment.NewLine}{Environment.NewLine}" +
                $"{(ex is null ? "" : ex.GetType().Name + ": " + ex.Message + Environment.NewLine + Environment.NewLine)}" +
                $"Details were written to:{Environment.NewLine}{StartupErrorFile}");
        }
    }

    private static string Describe(Exception ex)
    {
        var text = $"{ex.GetType().Name}: {ex.Message}";
        if (ex.InnerException is not null)
        {
            text += $" | inner: {ex.InnerException.GetType().Name}: {ex.InnerException.Message}";
        }
        if (!string.IsNullOrWhiteSpace(ex.StackTrace))
        {
            var first = ex.StackTrace!.Split('\n');
            text += " | at " + first[0].Trim();
        }
        return text;
    }

    private static void Write(string level, string message)
    {
        // Logging must never take the app down, and it must never fail without a word either:
        // an empty log is what cost a day of guessing. Both ways the log itself can fail are
        // named, and what failed is written where a crash report still carries it.
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(LogDirectory);
            }
            catch (Exception ex)
            {
                Complain("the log folder could not be made", ex);
                return;
            }

            try
            {
                _file ??= LogFile;
                File.AppendAllText(_file, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{level}] {message}{Environment.NewLine}");
            }
            catch (Exception ex)
            {
                Complain("a line could not be written", ex);
            }
        }
    }

    /// <summary>
    /// The log is the thing that failed, so this cannot go in the log. It goes to the trace
    /// listener - which is what a debugger and a crash report pick up - and always to a small
    /// file in the temp folder, which needs no permission to write. Nothing in here may throw.
    /// Windows has no per-user system log a program can write to without an extra dependency,
    /// so those two are the equivalent of the Mac's os_log line.
    /// </summary>
    private static void Complain(string what, Exception ex)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} MatboHub log: {what}: {Describe(ex)}";
        try { Trace.WriteLine(line, "MatboHub"); } catch { }
        try
        {
            File.AppendAllText(Path.Combine(Path.GetTempPath(), "MatboHub-log-failures.txt"), line + Environment.NewLine);
        }
        catch
        {
            // nothing left to write to
        }
    }
}

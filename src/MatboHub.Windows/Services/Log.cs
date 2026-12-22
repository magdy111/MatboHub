using System;
using System.Diagnostics;
using System.IO;

namespace MatboHub.Services;

public static class Log
{
    private static readonly object Gate = new();
    private static string? _file;

    /// <summary>
    /// The log has a ceiling and turns over. It used to grow for ever, and a Hub left running for
    /// weeks ended up with a file nobody could read and a report that carried the wrong end of it.
    /// Two megabytes is far more than one report needs and small enough to open in an editor.
    /// </summary>
    public const long MaxBytes = 2 * 1024 * 1024;

    /// <summary>hub.log.1 and hub.log.2, so the line before a crash is still there after a roll.</summary>
    public const int KeepFiles = 2;

    private static long _size = -1;
    private static DateTimeOffset _diskFullUntil = DateTimeOffset.MinValue;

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

    public static string LogDirectory => Path.Combine(DataDirectory, "logs");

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

            // A full disk is not something to fight: the Hub keeps running, says it once, and
            // stops trying for a minute instead of throwing on every line.
            if (DateTimeOffset.Now < _diskFullUntil) return;

            try
            {
                _file ??= LogFile;
                var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{level}] {message}{Environment.NewLine}";

                if (_size < 0) _size = SizeOf(_file);
                if (_size + line.Length > MaxBytes) _size = Rotate(_file);

                File.AppendAllText(_file, line);
                _size += line.Length;
            }
            catch (IOException ex) when (IsDiskFull(ex))
            {
                _diskFullUntil = DateTimeOffset.Now.AddMinutes(1);
                Complain("the disk is full, so the log stops for a minute", ex);
            }
            catch (Exception ex)
            {
                Complain("a line could not be written", ex);
            }
        }
    }

    private static long SizeOf(string path)
    {
        try
        {
            return File.Exists(path) ? new FileInfo(path).Length : 0;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    /// <summary>
    /// hub.log becomes hub.log.1, .1 becomes .2, and .2 goes. The file is only ever moved whole,
    /// so a line is never cut in half, and a roll that fails leaves the log where it was.
    /// </summary>
    private static long Rotate(string path)
    {
        try
        {
            for (var i = KeepFiles; i >= 1; i--)
            {
                var older = i == 1 ? path + ".1" : path + "." + i;
                var newer = i == 1 ? path : path + "." + (i - 1);
                if (i > 1 && !File.Exists(newer)) continue;
                if (!File.Exists(newer)) continue;

                if (File.Exists(older)) File.Delete(older);
                File.Move(newer, older);
            }

            return 0;
        }
        catch (Exception ex)
        {
            Complain("the log could not be rotated", ex);
            return SizeOf(path);
        }
    }

    private static bool IsDiskFull(IOException ex)
    {
        // ERROR_DISK_FULL (0x70) and ERROR_HANDLE_DISK_FULL (0x27), as an HRESULT.
        var code = ex.HResult & 0xFFFF;
        return code == 0x70 || code == 0x27;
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

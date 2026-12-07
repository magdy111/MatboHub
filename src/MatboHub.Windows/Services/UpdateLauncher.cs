using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace MatboHub.Services;

/// <summary>
/// The step that makes an update look like a normal app update: the copy that installed it
/// quits, this one waits for it to be gone, starts the new build, and watches for the new
/// build to say it came up. If it does not, this puts the previous version back and leaves
/// one line saying which version is running now.
///
/// It runs in the new build's own exe, headless, started before the old copy exits.
/// </summary>
public static class UpdateLauncher
{
    public static int Run(int oldPid, string newExe, string id, string newVersion, string previousVersion, bool tray = false)
    {
        Log.Info($"Launcher: {newVersion} taking over from pid {oldPid}");

        WaitForExit(oldPid, TimeSpan.FromSeconds(30));

        if (string.IsNullOrEmpty(newExe) || !File.Exists(newExe))
        {
            Log.Warn($"Launcher: the new build is not at '{newExe}'");
            Restore(id, previousVersion, newVersion, tray);
            return 2;
        }

        var marker = HealthWatch.Read();
        var watched = marker is not null && string.Equals(marker.Version, newVersion, StringComparison.OrdinalIgnoreCase);

        Process? started = null;
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = newExe,
                WorkingDirectory = Path.GetDirectoryName(newExe) ?? "",
                UseShellExecute = false
            };

            // --relaunch lets the new copy wait for the single-instance lock instead of
            // giving up if the old process is a moment slower to let go than expected.
            startInfo.ArgumentList.Add("--relaunch");

            // A Hub that was in the tray comes back to the tray: a start that is not a user launch
            // raises no window, the same rule a start with Windows follows.
            if (tray) startInfo.ArgumentList.Add("--tray");
            started = Process.Start(startInfo);

            Log.Info($"Launcher: started {newExe}{(started is null ? "" : $" (pid {started.Id})")}");
        }
        catch (Exception ex)
        {
            Log.Warn($"Launcher: the new build did not start ({ex.Message})");
        }

        var begun = DateTimeOffset.UtcNow;
        while (true)
        {
            Thread.Sleep(500);

            var exited = started is null || started.HasExited;
            var verdict = LaunchWatch.Decide(
                watched,
                watched && HealthWatch.Read() is null,
                exited,
                (int)(DateTimeOffset.UtcNow - begun).TotalSeconds);

            if (verdict == LaunchWatch.Verdict.Wait) continue;

            if (verdict == LaunchWatch.Verdict.Confirmed)
            {
                Log.Info($"Launcher: {newVersion} confirmed it started, nothing left to do");
                return 0;
            }

            if (verdict == LaunchWatch.Verdict.RunningWithoutMarker)
            {
                // No marker to watch: the new build is up and staying up, which is the answer.
                Log.Info($"Launcher: {newVersion} is running, no marker was set for it");
                return 0;
            }

            if (started is not null && started.HasExited)
                Log.Warn($"Launcher: {newVersion} exited with code {started.ExitCode} before confirming");
            else
                Log.Warn($"Launcher: {newVersion} was still silent after {LaunchWatch.AliveCeilingSeconds} s, putting the previous version back");

            break;
        }

        try
        {
            // A copy that never confirmed is ended before the old one is started, so the two
            // are not fighting over the single-instance lock.
            if (started is not null && !started.HasExited) started.Kill(entireProcessTree: true);
        }
        catch (Exception ex)
        {
            Log.Warn($"Launcher: the silent copy could not be ended ({ex.Message})");
        }

        Restore(id, previousVersion, newVersion, tray);
        return 1;
    }

    private static void WaitForExit(int pid, TimeSpan timeout)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            if (!process.WaitForExit((int)timeout.TotalMilliseconds))
            {
                Log.Warn($"Launcher: pid {pid} is still running after {timeout.TotalSeconds:0} s, going ahead");
            }
            else
            {
                Log.Info($"Launcher: pid {pid} has exited");
            }
        }
        catch (ArgumentException)
        {
            Log.Info("Launcher: the old copy is already gone");
        }
        catch (Exception ex)
        {
            Log.Warn($"Launcher: could not wait for the old copy ({ex.Message})");
        }
    }

    /// <summary>Back to the version that was working, with the shortcut pointing at it again.</summary>
    private static void Restore(string id, string previousVersion, string newVersion, bool tray)
    {
        if (string.IsNullOrEmpty(previousVersion))
        {
            Log.Warn("Launcher: there is no previous version to go back to");
            return;
        }

        var previousExe = InstallService.ExePathFor(id, previousVersion);
        if (string.IsNullOrEmpty(previousExe))
        {
            Log.Warn($"Launcher: {previousVersion} is not on disk, so nothing could be put back");
            return;
        }

        // A release that will not start is the failure worth hearing about before anyone asks.
        AutoReport.Failure("startup", id, $"{newVersion} did not start, {previousVersion} was put back", waitForSend: true);

        HealthWatch.Clear();
        InstallService.SetPointer(id, previousVersion);
        ShortcutService.PointAt(previousExe);
        HealthWatch.WriteNotice("health.still", newVersion, previousVersion);

        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = previousExe,
                WorkingDirectory = Path.GetDirectoryName(previousExe) ?? "",
                UseShellExecute = false
            };

            startInfo.ArgumentList.Add("--relaunch");
            if (tray) startInfo.ArgumentList.Add("--tray");
            Process.Start(startInfo);

            Log.Info($"Launcher: put {previousVersion} back");
        }
        catch (Exception ex)
        {
            Log.Error($"Launcher: {previousVersion} could not be started", ex);
        }

        // The copy that was restored may predate the notice file, so the line is also shown
        // here: which version he is on now, and nothing to do about it.
        Localization.Load();
        NativeMessageBox.ShowError(
            string.Format(Localization.T("native.rollback"), newVersion, previousVersion),
            "MatboHub");
    }
}

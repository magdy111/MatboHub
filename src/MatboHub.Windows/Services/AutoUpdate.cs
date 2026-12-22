using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MatboHub.Models;

namespace MatboHub.Services;

/// <summary>
/// Takes an update without being asked, and only at a moment when nothing can be interrupted:
/// no install running, no build running, no update already waiting to prove it started, and the
/// window either hidden in the tray or in the background for two minutes. The install itself runs
/// only when the elevated helper answers, so it never puts a permission prompt on screen that
/// nobody asked for; when the helper is down the release waits for one click instead.
/// </summary>
public static class AutoUpdate
{
    private static int _running;
    private static bool _hidden;
    private static DateTimeOffset _lastActive = DateTimeOffset.Now;

    public static string Status { get; private set; } = "";

    /// <summary>
    /// Called when the window comes to the front (true) or goes into the tray (false). There is no
    /// deactivation event on this Window type, so "he is not looking at it" is measured as time
    /// since the last time it was activated, which needs no type this project does not already use.
    /// </summary>
    public static void NoteWindow(bool visible)
    {
        if (visible)
        {
            _hidden = false;
            _lastActive = DateTimeOffset.Now;
        }
        else
        {
            _hidden = true;
        }
    }

    private static bool Quiet =>
        _hidden || DateTimeOffset.Now - _lastActive >= TimeSpan.FromMinutes(2);

    public static async Task RunAsync(UpdateService updates)
    {
        if (Interlocked.CompareExchange(ref _running, 1, 0) != 0) return;

        try
        {
            await RunCoreAsync(updates);
        }
        catch (Exception ex)
        {
            Log.Error("Auto: the automatic update stopped with an error", ex);
        }
        finally
        {
            Interlocked.Exchange(ref _running, 0);
        }
    }

    private static async Task RunCoreAsync(UpdateService updates)
    {
        var settings = SettingsStore.Load();
        // The public build never installs by itself: the person presses the button.
        if (BuildInfo.IsPublic || !settings.AutoUpdate) return;

        var wait = AutoUpdateGate.WaitReason(
            InstallService.IsInstalling,
            AutoUpdateGate.HubUpdatePending(),
            BuildInProgress(),
            Quiet,
            updates.IsOffline);
        if (wait is not null)
        {
            Log.Info($"Auto: {wait}, waiting");
            return;
        }

        // An app that is in the middle of work is never closed for an update. It is skipped
        // here and looked at again on the next check, once it is idle.
        var candidates = updates.Rows.ToList();
        AppRow? row = null;
        foreach (var candidate in candidates)
        {
            row = await Task.Run(() => AutoUpdateGate.PickRow(
                new[] { candidate },
                r => r.HasUpdate && r.CanInstall && !Attempted(settings, r),
                r => string.Equals(r.Id, "matbo-hub", StringComparison.OrdinalIgnoreCase),
                r => AppActivity.CheckAsync(r.Id, CurrentFolder(r.Id)).GetAwaiter().GetResult(),
                (r, why) => Log.Info($"Auto: {r.Id} {r.AvailableVersion} is waiting, the app is busy ({why})")));
            if (row is not null) break;
        }

        if (row is null) return;

        var entry = AppRegistry.All.FirstOrDefault(e => string.Equals(e.Id, row.Id, StringComparison.OrdinalIgnoreCase));
        if (entry is null) return;

        var release = ReleasesClient.CachedFor(entry, updates.Channel)?.Release;
        var asset = release?.AppAsset(entry.Id);
        if (release is null || asset is null)
        {
            Log.Warn($"Auto: {row.Id} {row.AvailableVersion} has no release the Hub can read, waiting for the next check");
            return;
        }

        // A connection he pays for by the byte: no update starts on its own. It waits, and the
        // page already shows the size next to the button, so one press is all it takes.
        if (Metered.IsMetered())
        {
            Status = string.Format(Localization.T("auto.metered"), row.Title, release.Version, ReleaseSize(asset.Size));
            Log.Info($"Auto: {row.Id} {release.Version} ({ReleaseSize(asset.Size)}) waits, the connection is metered");
            return;
        }

        // The helper decides whether this can be silent. Without it the install would raise a
        // permission prompt, which is the one thing an automatic update must never do.
        var helper = await Task.Run(() => HelperTask.Query());
        if (!helper.Running)
        {
            Status = Localization.T("auto.needsclick");
            Log.Warn($"Auto: {row.Id} {release.Version} waits for one click, the helper is not answering " +
                     $"(registered {helper.Registered}, key present {helper.KeyPresent})");
            return;
        }

        // Written before the download, so a crash or a failed install never loops on one release.
        Remember(settings, row);

        var temp = System.IO.Path.Combine(Log.DataDirectory, "downloads", $"{row.Id}-{release.Version}");
        Status = string.Format(Localization.T("auto.installing"), row.Title, release.Version);
        Log.Info($"Auto: downloading {asset.Name} for {row.Id} {release.Version}");

        // Through the transfer service, so a silent update and a clicked one are never two
        // writers on one set of part files, and so the pages can show what is happening.
        var download = await TransferService.StartAsync(row.Id, row.Title, release.Version, release, asset, temp);
        if (!download.Ok || string.IsNullOrEmpty(download.FilePath))
        {
            // Not a reason to give up on this version: it is tried again after a pause.
            ForgetAfterDownloadFailure(settings, row);
            Log.Warn($"Auto: {row.Id} {release.Version} was not downloaded ({download.Message}), trying again in {AutoAttempts.DownloadPause.TotalMinutes:0} minutes");
            return;
        }

        var previous = InstallService.CurrentVersion(row.Id);
        var install = await InstallService.RequestInstallAsync(row.Id, release.Version, download.FilePath!, download.Sha256);
        if (!install.Ok)
        {
            Log.Warn($"Auto: {row.Id} {release.Version} did not install ({install.Message})");
            AutoReport.Failure("auto-install", row.Id, $"Automatic install failed: {install.Message}");
            return;
        }

        Log.Info($"Auto: {row.Id} {release.Version} installed, previous was '{previous}'");

        if (string.Equals(row.Id, "matbo-hub", StringComparison.OrdinalIgnoreCase))
        {
            HelperClient.Shortcut("matbo-hub", "MatboHub", install.ExePath);
            InstalledAppsService.Sync();

            // The same handoff the button uses: a detached launcher starts the new build, waits
            // for it to confirm it started, and puts the previous version back when it does not.
            var running = InstallService.RunningVersion("matbo-hub");
            if (string.IsNullOrEmpty(running)) running = previous;

            // Quiet: the new copy goes to the tray, and the notification is what offers it.
            if (App.StartUpdateHandoff("matbo-hub", install.ExePath, release.Version, running, quiet: true))
            {
                Notify.UpdateReady(release.Version);
                Log.Info("Auto: the new build is taking over, closing this copy");
                var queue = App.Main?.DispatcherQueue;
                if (queue is not null)
                {
                    queue.TryEnqueue(() => App.Shutdown());
                }
                else
                {
                    // Started with Windows and still headless: there is no window to marshal to.
                    App.Shutdown();
                }

                return;
            }

            Log.Warn("Auto: the new build is installed but the launcher did not start, it takes over on the next start");
            return;
        }

        HelperClient.Shortcut(row.Id, entry.Name, install.ExePath);
        InstalledAppsService.Sync();

        var oldFolder = System.IO.Path.Combine(InstallService.AppRoot(row.Id), previous);
        if (!string.IsNullOrEmpty(previous))
        {
            // Looked at again now: the download took time, and the app may have started work.
            var now = await AppActivity.CheckAsync(row.Id, oldFolder);
            switch (AutoUpdateGate.DecideAfterInstall(now))
            {
                case AutoUpdateGate.AfterInstall.LeaveRunning:
                    Log.Info($"Auto: {row.Id} is busy ({now.Reason}), the new version is installed and it keeps running; it starts on the new version next time");
                    break;
                case AutoUpdateGate.AfterInstall.Relaunch:
                    // No kill: a copy that does not close on request keeps running.
                    if (AppRelauncher.CloseUnder(oldFolder, TimeSpan.FromSeconds(10), allowKill: false))
                        AppRelauncher.Start(install.ExePath);
                    else
                        Log.Info($"Auto: {row.Id} did not close, it keeps running on the old version");
                    break;
            }
        }

        Status = "";
    }

    /// <summary>A size the person can read, for the line that asks before a download.</summary>
    private static string ReleaseSize(long bytes)
    {
        if (bytes <= 0) return "";
        string[] units = { "B", "KB", "MB", "GB" };
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1) { value /= 1024; unit++; }
        return unit == 0 ? $"{value:0} {units[unit]}" : $"{value:0.#} {units[unit]}";
    }

    private static string CurrentFolder(string id)
    {
        var version = InstallService.CurrentVersion(id);
        return string.IsNullOrEmpty(version) ? "" : System.IO.Path.Combine(InstallService.AppRoot(id), version);
    }

    // Pauses after a failed download live in memory for the length of the session. The saved
    // list belongs to the settings object of this run, which is loaded afresh every time.
    private static readonly System.Collections.Generic.Dictionary<string, DateTimeOffset> Pauses =
        new(StringComparer.OrdinalIgnoreCase);

    private static AutoAttempts Attempts(HubSettings settings) =>
        new(settings.AutoAttempted, Pauses);

    private static bool Attempted(HubSettings settings, AppRow row) =>
        !Attempts(settings).MayTry(AutoAttempts.Key(row.Id, row.AvailableVersion), DateTimeOffset.Now);

    private static void Remember(HubSettings settings, AppRow row)
    {
        Attempts(settings).Started(AutoAttempts.Key(row.Id, row.AvailableVersion));
        SettingsStore.Save(settings);
    }

    private static void ForgetAfterDownloadFailure(HubSettings settings, AppRow row)
    {
        Attempts(settings).DownloadFailed(AutoAttempts.Key(row.Id, row.AvailableVersion), DateTimeOffset.Now);
        SettingsStore.Save(settings);
    }

    /// <summary>
    /// A build the Builder is running. Another program's dotnet or MSBuild process is none of the
    /// Hub's business, and it must not hold updates back for as long as an editor is open.
    /// </summary>
    private static bool BuildInProgress() => BuildLock.IsBusy;
}

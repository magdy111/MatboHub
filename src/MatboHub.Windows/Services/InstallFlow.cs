using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using MatboHub.Models;

namespace MatboHub.Services;

/// <summary>How an install asked for from a card or a tile ended.</summary>
public sealed class InstallOutcome
{
    public bool Ok { get; init; }
    public bool Cancelled { get; init; }
    public string Message { get; init; } = "";

    /// <summary>What went wrong, as a name the page can turn into its own words.</summary>
    public string Code { get; init; } = "";
}

/// <summary>
/// Installing an app from wherever it was asked for - a card, a tile, the app page - so the
/// button that starts it does not have to take the person somewhere else first.
///
/// The transfer belongs to the app, not to the surface that started it: the same one is
/// joined from anywhere, and every surface that shows transfers shows this one.
/// </summary>
public static class InstallFlow
{
    public static async Task<InstallOutcome> RunAsync(RegistryEntry entry, ReleaseInfo release, ReleaseAsset asset)
    {
        // Read before the install moves the pointer, so a copy that will not start can still
        // name the version to go back to.
        var pointerBefore = InstallService.CurrentVersion(entry.Id);

        var oldFolder = string.IsNullOrEmpty(pointerBefore) ? "" : InstallService.VersionFolder(entry.Id, pointerBefore);
        var isHub = string.Equals(entry.Id, "matbo-hub", StringComparison.OrdinalIgnoreCase);
        var appWasRunning = !string.IsNullOrEmpty(oldFolder) && !isHub && AppRelauncher.IsRunningUnder(oldFolder);

        // In the profile rather than %TEMP%, so a download that stops can resume next time.
        var temp = Path.Combine(Log.DataDirectory, "downloads", $"{entry.Id}-{release.Version}");

        // A patch update first, when this version publishes one built from exactly the version
        // that is installed. It rebuilds the package on the machine and hands that to the same
        // installer; anything at all going wrong falls through to the full download below.
        InstallResult install;
        var delta = DeltaUpdate.Find(release, pointerBefore);
        DeltaPackage? patched = null;

        if (delta is not null)
        {
            TransferService.Mark(TransferStage.Downloading);
            patched = await DeltaUpdate.BuildAsync(entry, release, delta, pointerBefore, CancellationToken.None);
        }

        if (patched is not null)
        {
            TransferService.Mark(TransferStage.Installing);
            install = await InstallService.RequestInstallAsync(entry.Id, release.Version, patched.Path, patched.Sha256);
        }
        else
        {
            var download = await TransferService.StartAsync(entry.Id, entry.Name, release.Version, release, asset, temp);

            if (download.Cancelled)
            {
                TransferService.Mark(TransferStage.Cancelled, download.Message);
                return new InstallOutcome { Cancelled = true, Message = download.Message, Code = download.Code };
            }

            if (!download.Ok || string.IsNullOrEmpty(download.FilePath))
            {
                TransferService.Mark(TransferStage.Failed, download.Message);
                AutoReport.Failure("install", entry.Id, $"Download failed: {download.Message}");
                return new InstallOutcome { Message = download.Message, Code = download.Code };
            }

            TransferService.Mark(TransferStage.Installing);
            install = await InstallService.RequestInstallAsync(entry.Id, release.Version, download.FilePath!, download.Sha256);
        }

        TransferService.Mark(install.Ok ? TransferStage.Done : TransferStage.Failed, install.Message);

        if (install.Cancelled)
        {
            return new InstallOutcome { Cancelled = true, Message = install.Message, Code = install.Code };
        }

        if (!install.Ok)
        {
            AutoReport.Failure("install", entry.Id, $"Install failed: {install.Message}");
            return new InstallOutcome { Message = install.Message, Code = install.Code };
        }

        if (isHub)
        {
            ShortcutService.PointAt(install.ExePath);
        }
        else
        {
            ShortcutService.EnsureApp(entry.Name, install.ExePath);
        }

        InstalledAppsService.Sync();

        // The lists are built from the installed versions, so they are asked again before the
        // card is drawn without a progress strip.
        App.Updates.PrimeFromRegistry();
        ShellState.RaiseChanged();

        if (isHub)
        {
            var runningBefore = InstallService.RunningVersion("matbo-hub");
            if (string.IsNullOrEmpty(runningBefore)) runningBefore = pointerBefore;

            if (App.StartUpdateHandoff("matbo-hub", install.ExePath, release.Version, runningBefore))
            {
                App.Shutdown();
            }

            return new InstallOutcome { Ok = true, Message = install.Message };
        }

        // An app that was open when its update landed is closed and started again, unless it is
        // in the middle of work - a card cannot ask, so a busy app keeps running on the old
        // version and starts on the new one next time.
        if (appWasRunning)
        {
            var now = await AppActivity.CheckAsync(entry.Id, oldFolder);
            if (!now.Busy)
            {
                AppRelauncher.CloseUnder(oldFolder, TimeSpan.FromSeconds(5));
                AppRelauncher.Start(install.ExePath);
            }
            else
            {
                Log.Info($"Install: {entry.Id} is busy ({now.Reason}), the new version waits for the next start");
            }
        }

        return new InstallOutcome { Ok = true, Message = install.Message };
    }
}

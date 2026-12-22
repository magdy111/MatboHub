using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using MatboHub.Models;

namespace MatboHub.Services;

public sealed class InstallResult
{
    public bool Ok { get; init; }
    public string Message { get; init; } = "";
    public string Folder { get; init; } = "";
    public string ExePath { get; init; } = "";
    public bool Cancelled { get; init; }
    /// <summary>A short name for what went wrong, so the page can say it in its own language.</summary>
    public string Code { get; init; } = "";
}

/// <summary>
/// Installs under C:\Program Files\MatboHub\apps\&lt;id&gt;\&lt;version&gt;, the way normal Windows
/// apps install. Version folders are written only by an elevated instance; the mutable
/// state (pointer, installed.json, logs) stays in the user's profile so rollback and
/// version checks never need a prompt.
/// </summary>
public static class InstallService
{
    private static int _installing;

    /// <summary>True while an install is being handed to the helper or the elevated copy.
    /// The automatic updater reads it so two installs never run at once.</summary>
    public static bool IsInstalling => Volatile.Read(ref _installing) > 0;

    public static string InstallRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Legacy.InstallRootName());

    public static string AppRoot(string id) => Path.Combine(InstallRoot, "apps", id);

    public static string VersionFolder(string id, string version) => Path.Combine(AppRoot(id), version);

    private const string ArchiveName = "_archive";

    // Never more than two packages kept: the newest two, oldest goes first.
    private const int MaxArchivedVersions = 2;

    /// <summary>Where the downloaded package for each version is kept, one zip per version.</summary>
    public static string ArchiveFolder(string id) => Path.Combine(AppRoot(id), ArchiveName);

    private static string PointerFolder => Path.Combine(Log.DataDirectory, "pointers");

    private static string PointerFile(string id) => Path.Combine(PointerFolder, id + ".txt");

    private static string ResultFile => Path.Combine(Log.DataDirectory, "install-result.txt");

    /// <summary>Where an elevated run leaves its answer, for a caller that has to clear it first.</summary>
    public static string ResultFilePath => ResultFile;

    /// <summary>The exe inside a version folder, or "" when that version is not on disk.</summary>
    public static string ExePathFor(string id, string version)
    {
        try
        {
            var folder = VersionFolder(id, version);
            if (!Directory.Exists(folder))
            {
                // An app that was renamed keeps its earlier builds under the old id. They are
                // not moved: the new build lands in its own folder and this stops mattering,
                // but until then the copy already on the machine still has to be launchable.
                var legacy = Legacy.OldVersionFolder(id, version);
                if (legacy is null) return "";
                folder = legacy;
            }

            return FindExe(folder, id) ?? "";
        }
        catch (Exception ex)
        {
            Log.Warn($"Install: could not look up {id} {version} ({ex.Message})");
            return "";
        }
    }

    public static string CurrentVersion(string id)
    {
        try
        {
            var pointer = PointerFile(id);
            return File.Exists(pointer) ? File.ReadAllText(pointer).Trim() : "";
        }
        catch (Exception ex)
        {
            Log.Warn($"Install: could not read the pointer for {id}: {ex.Message}");
            return "";
        }
    }

    /// <summary>
    /// Unelevated side: relaunch this same exe with "runas" so Windows shows its one
    /// permission prompt, wait for it, and read back what it did.
    /// </summary>
    public static InstallResult RequestInstall(string id, string version, string zipPath, string sha256)
    {
        var exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe) || !exe.EndsWith("MatboHub.exe", StringComparison.OrdinalIgnoreCase))
        {
            return new InstallResult { Message = "Could not find the Hub executable to elevate", Code = "elevate_not_found" };
        }

        try { if (File.Exists(ResultFile)) File.Delete(ResultFile); } catch { }

        var arguments =
            $"--install \"{id}\" \"{version}\" \"{zipPath}\" \"{sha256}\" --state \"{Log.DataDirectory}\"";
        var startInfo = new ProcessStartInfo
        {
            FileName = exe,
            Arguments = arguments,
            UseShellExecute = true,
            Verb = "runas"
        };

        try
        {
            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return new InstallResult { Message = "Windows did not start the elevated process", Code = "elevate_not_started" };
            }

            Log.Info($"Install: waiting for the elevated process (pid {process.Id})");
            if (!process.WaitForExit(10 * 60 * 1000))
            {
                return new InstallResult { Message = "The elevated install did not finish within ten minutes", Code = "elevate_timeout" };
            }

            Log.Info($"Install: elevated process exited with {process.ExitCode}");
            return ReadResultFile();
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            Log.Info("Install: the user cancelled the permission prompt");
            return new InstallResult { Cancelled = true, Message = "The install was cancelled at the Windows permission prompt", Code = "prompt_cancelled" };
        }
        catch (Exception ex)
        {
            Log.Error("Install: could not start the elevated process", ex);
            return new InstallResult { Message = $"Could not start the elevated install: {ex.Message}" };
        }
    }

    /// <summary>
    /// One permission prompt for the machine, then never again: the helper does the install
    /// when it is registered and answering, and this falls back to a prompt when it is not.
    /// A refusal from the helper is an answer, not a reason to ask Windows the same question.
    /// </summary>
    public static async Task<InstallResult> RequestInstallAsync(string id, string version, string zipPath, string sha256)
    {
        Interlocked.Increment(ref _installing);
        try
        {
            return await RequestInstallCoreAsync(id, version, zipPath, sha256);
        }
        finally
        {
            Interlocked.Decrement(ref _installing);
        }
    }

    private static async Task<InstallResult> RequestInstallCoreAsync(string id, string version, string zipPath, string sha256)
    {
        // Before anything is written: the app being replaced has to be gone. One request to close
        // is not a promise - an app that is saving, or one showing a prompt, is still there a
        // moment later - so the Hub waits for it and, if it will not go, says which app is still
        // open instead of failing on a locked file with nothing said.
        var running = await WaitForAppToCloseAsync(id);
        if (running is not null) return running;

        var viaHelper = await HelperClient.InstallAsync(id, version, zipPath, sha256);
        if (viaHelper is not null)
        {
            Log.Info($"Install: the helper answered ok={viaHelper.Ok} {viaHelper.Message}");
            return viaHelper;
        }

        // Registered but not running happens after an idle exit or a reboot before logon.
        // Asking the task to start it costs nothing and saves the prompt.
        if (HelperTask.IsRegistered(out _) && HelperTask.Start(out var started))
        {
            Log.Info($"Install: asked the task to start the helper ({started})");
            await Task.Delay(1500);

            viaHelper = await HelperClient.InstallAsync(id, version, zipPath, sha256);
            if (viaHelper is not null)
            {
                Log.Info($"Install: the helper answered after a start, ok={viaHelper.Ok}");
                return viaHelper;
            }
        }

        // Loud on purpose: this is the path that puts a permission dialog in front of him, and
        // it must never happen without a line in the log that says why.
        Log.Warn("Install: the helper is not answering, so this install needs a Windows permission prompt");
        return await Task.Run(() => RequestInstall(id, version, zipPath, sha256));
    }

    /// <summary>
    /// Waits for the app whose files are about to be replaced to close, and answers with what to
    /// tell the person when it will not. The Hub itself is left out: it replaces a folder for a
    /// version that is not running, and its own hand-off already waits for the old copy.
    /// </summary>
    private static async Task<InstallResult?> WaitForAppToCloseAsync(string id)
    {
        if (string.Equals(id, "matbo-hub", StringComparison.OrdinalIgnoreCase)) return null;

        var name = "";
        try
        {
            var current = CurrentVersion(id);
            if (!string.IsNullOrEmpty(current))
            {
                name = Path.GetFileNameWithoutExtension(ExePathFor(id, current));
            }

            if (string.IsNullOrEmpty(name))
            {
                var installed = InstalledStore.Load();
                if (installed.TryGetValue(id, out var entry) && !string.IsNullOrEmpty(entry.Path))
                {
                    name = Path.GetFileNameWithoutExtension(entry.Path);
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Install: could not work out which app to wait for ({ex.Message})");
        }

        if (string.IsNullOrEmpty(name)) return null;

        var left = await ProcessWait.WaitAsync(name, ProcessWait.Default);
        if (left.Length == 0) return null;

        Log.Warn($"Install: {id} was not installed because {name} is still open ({string.Join(", ", left)})");
        return new InstallResult
        {
            Message = $"{name} is still open",
            Code = "app_running"
        };
    }

    /// <summary>The permission-prompt path: the same work, run from an elevated copy of this exe.</summary>
    public static InstallResult ExecuteElevated(string id, string version, string zipPath, string expectedSha)
        => ExecuteCore(id, version, zipPath, expectedSha);

    /// <summary>
    /// The work itself, shared by the elevated copy and the helper. It re-checks the hash,
    /// because the file passed in has been sitting in a folder the unelevated process could
    /// also write to.
    /// </summary>
    public static InstallResult ExecuteCore(string id, string version, string zipPath, string expectedSha)
    {
        // Before anything touches the disk: the id and the version are plain names, and the
        // folder they make is directly inside this app's own folder. Nothing a caller passes can
        // reach a delete anywhere else.
        var refused = BuilderRules.CheckInstallTarget(Path.Combine(InstallRoot, "apps"), id, version);
        if (refused is not null)
        {
            Log.Warn($"Install: refused {id} {version} ({refused})");
            return new InstallResult { Message = refused };
        }

        try
        {
            if (!File.Exists(zipPath))
            {
                return new InstallResult { Message = $"The downloaded file is gone: {zipPath}" };
            }

            var actual = ComputeSha256(zipPath);
            if (string.IsNullOrEmpty(expectedSha) || !string.Equals(actual, expectedSha, StringComparison.OrdinalIgnoreCase))
            {
                Log.Warn($"Install: hash changed before install. expected {expectedSha}, got {actual}");
                return new InstallResult { Message = "The file changed after it was checked, so it was not installed", Code = "file_changed" };
            }

            var root = AppRoot(id);
            Directory.CreateDirectory(root);

            var target = VersionFolder(id, version);
            // Unpack beside the real folder first. The existing copy (which may be the one
            // running right now) is only touched once the new files are known to be whole,
            // and a failed unpack leaves nothing half-written behind.
            var staging = target + ".part";
            if (Directory.Exists(staging)) Directory.Delete(staging, true);
            Directory.CreateDirectory(staging);
            try
            {
                // .NET refuses entries that would land outside the target folder, so a
                // crafted zip cannot escape into the rest of the disk.
                ZipFile.ExtractToDirectory(zipPath, staging);
            }
            catch (Exception)
            {
                try { Directory.Delete(staging, true); } catch (Exception) { /* cleaned on the next try */ }
                throw;
            }

            if (Directory.Exists(target))
            {
                Log.Info($"Install: replacing the existing {id} {version} folder");
                try { Directory.Delete(target, true); }
                catch (Exception ex)
                {
                    try { Directory.Delete(staging, true); } catch (Exception) { /* cleaned on the next try */ }
                    Log.Warn($"Install: the existing {id} {version} folder is in use ({ex.GetType().Name})");
                    return new InstallResult { Message = "This version is open right now. Close it and try again", Code = "version_running" };
                }
            }
            Directory.Move(staging, target);
            Log.Info($"Install: extracted into {target}");

            var exe = FindExe(target, id);
            if (exe is null)
            {
                Directory.Delete(target, true);
                return new InstallResult { Message = "The zip contains no .exe file", Code = "zip_no_exe" };
            }

            var all = InstalledStore.Load();
            all.TryGetValue(id, out var previous);
            // A second update before the first one has proved it started must not make the unproven
            // version the rollback target: the last version that did start stays the one to go back to.
            var previousVersion = PendingMarker.RollbackBase(previous?.Version ?? "", PendingMarker.Read(id));

            Directory.CreateDirectory(PointerFolder);
            SafeFile.WriteAll(PointerFile(id), version);

            all[id] = new InstalledApp
            {
                Version = version,
                Path = exe,
                Sha256 = actual,
                PreviousVersion = previousVersion,
                InstalledAt = DateTimeOffset.Now
            };
            InstalledStore.Save(all);

            ArchiveZip(id, version, zipPath);

            // The new copy has to prove it started before the previous folder is allowed to
            // go, so a version that dies on launch can be put back without a download.
            PendingMarker.Write(id, version, previousVersion);
            PruneOtherVersions(id, version, previousVersion);

            Log.Info($"Install: {id} {version} is now current, previous was '{previousVersion}'");
            return new InstallResult { Ok = true, Message = "Installed", Folder = target, ExePath = exe };
        }
        catch (UnauthorizedAccessException ex)
        {
            Log.Error($"Install: access denied for {id}", ex);
            return new InstallResult { Message = "Windows refused the write to Program Files", Code = "program_files_refused" };
        }
        catch (Exception ex)
        {
            Log.Error($"Install failed for {id} {version}", ex);
            return new InstallResult { Message = $"Install failed: {ex.Message}" };
        }
    }

    /// <summary>
    /// The setup exe writes the app into apps\matbo-hub\&lt;version&gt; and then starts it. This
    /// notices that, and records the install the same way the Hub records its own, without
    /// asking Windows for anything. It also repairs the pointer when a newer setup replaced
    /// an older version while the pointer still named the old one.
    /// </summary>
    public static bool AdoptIfInstallerCopy(string id)
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe)) return false;

            var folder = Path.GetDirectoryName(exe);
            if (string.IsNullOrEmpty(folder)) return false;
            folder = folder.TrimEnd(Path.DirectorySeparatorChar);

            var root = AppRoot(id).TrimEnd(Path.DirectorySeparatorChar);
            if (!folder.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var version = Path.GetFileName(folder);
            if (string.IsNullOrEmpty(version)) return false;

            var pointerVersion = CurrentVersion(id);
            if (string.Equals(pointerVersion, version, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var all = InstalledStore.Load();
            all.TryGetValue(id, out var previous);

            Directory.CreateDirectory(PointerFolder);
            SafeFile.WriteAll(PointerFile(id), version);

            all[id] = new InstalledApp
            {
                Version = version,
                Path = exe,
                Sha256 = "",
                PreviousVersion = previous?.Version ?? "",
                InstalledAt = DateTimeOffset.Now
            };
            InstalledStore.Save(all);

            Log.Info($"Install: adopted the installed copy {version} at {folder}, pointer was '{pointerVersion}'");
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn($"Install: the installed copy could not be recorded: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Another Windows user may have installed this app already: the files are per machine, this
    /// Hub's list is per user. When this user's list has no record, record the newest version that
    /// is really on disk, so the app shows as installed and a later install treats it as the
    /// version to keep as rollback. Known limit: a newer install by one user still removes older
    /// folders that another user's list names, apart from the one kept as the rollback target.
    /// </summary>
    public static bool AdoptFromDisk(string id)
    {
        try
        {
            var all = InstalledStore.Load();
            if (all.ContainsKey(id)) return false;

            var root = AppRoot(id);
            if (!Directory.Exists(root)) return false;

            var names = new List<string>();
            foreach (var folder in Directory.GetDirectories(root)) names.Add(Path.GetFileName(folder));

            var version = DiskVersions.Newest(names);
            if (string.IsNullOrEmpty(version)) return false;

            var exe = ExePathFor(id, version);
            if (string.IsNullOrEmpty(exe)) return false;

            Directory.CreateDirectory(PointerFolder);
            SafeFile.WriteAll(PointerFile(id), version);
            all[id] = new InstalledApp { Version = version, Path = exe, Sha256 = "", PreviousVersion = "", InstalledAt = DateTimeOffset.Now };
            InstalledStore.Save(all);
            Log.Info($"Install: {id} {version} was already on this PC, recorded for this user");
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn($"Install: the copy on disk for {id} could not be recorded: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Deletes every version folder for this app except the one being installed, so nothing
    /// is left behind. The folder the running process sits in is attempted too and will
    /// normally refuse, which is expected and not worth a warning; the next update removes
    /// it once it is no longer in use. It never touches a folder it did not name as a
    /// version itself, and it never turns a failed delete into a failed install. Runs
    /// inside the elevated install, where writing to Program Files is already permitted,
    /// and again at start-up, where the delete usually lacks the rights and simply logs.
    /// </summary>
    public static void PruneOtherVersions(string id, string keepVersion, string keepWhilePending = "")
    {
        try
        {
            var root = AppRoot(id);
            if (!Directory.Exists(root)) return;

            var runningFolder = "";
            var processPath = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(processPath))
            {
                var directory = Path.GetDirectoryName(processPath);
                if (!string.IsNullOrEmpty(directory))
                {
                    runningFolder = directory.TrimEnd(Path.DirectorySeparatorChar);
                }
            }

            // If this copy is not running from the install folder, we cannot tell which
            // folder is in use, and guessing would delete the wrong thing.
            if (string.IsNullOrEmpty(runningFolder) || !IsUnderFolder(runningFolder, root))
            {
                Log.Info("Install: version cleanup skipped, this copy is not running from the install folder");
                return;
            }

            foreach (var folder in Directory.GetDirectories(root))
            {
                var name = Path.GetFileName(folder);
                if (!IsVersionName(name)) continue;
                if (string.Equals(name, keepVersion, StringComparison.OrdinalIgnoreCase)) continue;
                if (string.Equals(name, ArchiveName, StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.IsNullOrEmpty(keepWhilePending) &&
                    string.Equals(name, keepWhilePending, StringComparison.OrdinalIgnoreCase))
                {
                    Log.Info($"Install: {folder} stays until the new version confirms it started");
                    continue;
                }

                var isRunning = string.Equals(folder.TrimEnd(Path.DirectorySeparatorChar), runningFolder, StringComparison.OrdinalIgnoreCase);

                try
                {
                    Directory.Delete(folder, true);
                    Log.Info($"Install: removed the old version folder {folder}");
                }
                catch (Exception ex) when (isRunning)
                {
                    // Windows does not let a process delete the folder it runs from. The
                    // next update, started from a newer folder, gets it.
                    Log.Info($"Install: {folder} is the copy doing this install, it goes on the next update ({ex.GetType().Name})");
                }
                catch (UnauthorizedAccessException)
                {
                    Log.Info($"Install: {folder} needs rights this copy does not have, the next update will retry");
                }
                catch (Exception ex)
                {
                    Log.Warn($"Install: {folder} could not be removed, trying again next time: {ex.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Install: old version cleanup was skipped: {ex.Message}");
        }
    }

    /// <summary>
    /// Keeps the downloaded package beside the installed versions, so a release that turns
    /// out bad can be put back from the exact bytes that were checked. The file is byte
    /// identical to the release asset, so this costs a rename, not another download. Runs
    /// inside the elevated install because Program Files is not writable otherwise, and it
    /// is best effort: failing to archive never fails an install that already worked.
    /// </summary>
    private static void ArchiveZip(string id, string version, string zipPath)
    {
        try
        {
            if (string.IsNullOrEmpty(version) || string.IsNullOrEmpty(zipPath) || !File.Exists(zipPath))
            {
                Log.Info("Install: nothing to archive for this install");
                return;
            }

            var folder = ArchiveFolder(id);
            Directory.CreateDirectory(folder);

            // Trim before the new zip lands, so the folder never holds three even briefly.
            TrimArchive(folder, version);

            var target = Path.Combine(folder, version + ".zip");
            if (File.Exists(target))
            {
                Log.Info($"Install: {version} is already archived at {target}");
                return;
            }

            try
            {
                File.Move(zipPath, target);
            }
            catch (Exception)
            {
                File.Copy(zipPath, target, true);
                try { File.Delete(zipPath); } catch { }
            }

            Log.Info($"Install: archived {version} at {target}");
        }
        catch (Exception ex)
        {
            Log.Warn($"Install: the downloaded package could not be archived: {ex.Message}");
        }
    }

    /// <summary>
    /// Keeps the archive at two packages. The oldest goes first, compared as a version
    /// rather than as text, so 0.1.9 sorts below 0.1.10. Runs before the new zip is added.
    /// Best effort: a refused delete is logged at Info and the install carries on.
    /// </summary>
    private static void TrimArchive(string folder, string incomingVersion)
    {
        try
        {
            if (!Directory.Exists(folder)) return;

            var existing = Directory.GetFiles(folder, "*.zip")
                .Where(f => !Path.GetFileNameWithoutExtension(f).Equals(incomingVersion, StringComparison.OrdinalIgnoreCase))
                .ToList();

            while (existing.Count >= MaxArchivedVersions)
            {
                var oldest = existing[0];
                foreach (var candidate in existing)
                {
                    var olderThanOldest = VersionUtil.Compare(
                        Path.GetFileNameWithoutExtension(candidate),
                        Path.GetFileNameWithoutExtension(oldest)) < 0;
                    if (olderThanOldest) oldest = candidate;
                }

                try
                {
                    File.Delete(oldest);
                    Log.Info($"Install: archive holds two, removed {Path.GetFileName(oldest)}");
                }
                catch (Exception ex)
                {
                    Log.Info($"Install: archive could not remove {Path.GetFileName(oldest)} ({ex.Message}), carrying on");
                    break;
                }

                existing.Remove(oldest);
            }
        }
        catch (Exception ex)
        {
            Log.Info($"Install: the archive cap was skipped ({ex.Message})");
        }
    }

    /// <summary>Points the record at a version that is already on disk. No elevation needed.</summary>
    public static bool SetPointer(string id, string version)
    {
        try
        {
            if (string.IsNullOrEmpty(version)) return false;

            Directory.CreateDirectory(PointerFolder);
            SafeFile.WriteAll(PointerFile(id), version);

            var all = InstalledStore.Load();
            if (all.TryGetValue(id, out var state))
            {
                var exe = FindExe(VersionFolder(id, version), id);
                state.Version = version;
                if (exe is not null) state.Path = exe;
                state.InstalledAt = DateTimeOffset.Now;
                all[id] = state;
                InstalledStore.Save(all);
            }

            Log.Info($"Install: pointer for {id} set back to {version}");
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn($"Install: the pointer could not be set to {version} ({ex.Message})");
            return false;
        }
    }

    /// <summary>The version folder this process is running from, or "" when it is not installed.</summary>
    public static string RunningVersion(string id)
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe)) return "";
            var folder = Path.GetDirectoryName(exe);
            if (string.IsNullOrEmpty(folder)) return "";
            if (!IsUnderFolder(folder, AppRoot(id))) return "";
            return Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar));
        }
        catch (Exception)
        {
            return "";
        }
    }

    public static bool IsUnderFolder(string path, string root)
    {
        if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(root)) return false;
        var child = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var parent = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return child.StartsWith(parent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsVersionName(string name) => DiskVersions.IsVersionName(name);

    /// <summary>
    /// The version a rollback would land on: the one recorded as previous, and only while its
    /// folder is still on the machine. Empty when there is no honest target.
    /// </summary>
    public static string PreviousVersionOf(string id)
    {
        try
        {
            var all = InstalledStore.Load();
            if (!all.TryGetValue(id, out var state) || string.IsNullOrEmpty(state.PreviousVersion)) return "";
            return Directory.Exists(VersionFolder(id, state.PreviousVersion)) ? state.PreviousVersion : "";
        }
        catch (Exception ex)
        {
            Log.Warn($"Rollback: could not read the previous version of {id} ({ex.Message})");
            return "";
        }
    }

    /// <summary>
    /// Opens the app that is installed on this machine. It returns false when there is nothing
    /// on disk to open, so the caller can say so or send the person to the app's page instead.
    /// Every Open the Hub draws goes through here, so no two of them can mean different things.
    /// </summary>
    public static bool OpenInstalled(string id, out string error)
    {
        error = "";
        try
        {
            var all = InstalledStore.Load();
            if (!all.TryGetValue(id, out var state) || string.IsNullOrEmpty(state.Path) || !File.Exists(state.Path))
            {
                Log.Info($"Open: nothing installed to open for {id}");
                return false;
            }

            Process.Start(new ProcessStartInfo { FileName = state.Path, UseShellExecute = true });
            Log.Info($"Open: started {id} from {state.Path}");
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            Log.Warn($"Open: {id} did not start ({ex.Message})");
            return false;
        }
    }

    public static bool CanRollback(string id)
    {
        try
        {
            var all = InstalledStore.Load();
            if (!all.TryGetValue(id, out var state) || string.IsNullOrEmpty(state.PreviousVersion)) return false;
            return Directory.Exists(VersionFolder(id, state.PreviousVersion));
        }
        catch (Exception)
        {
            return false;
        }
    }

    public static void WriteResultFile(InstallResult result)
    {
        try
        {
            Directory.CreateDirectory(Log.DataDirectory);
            File.WriteAllLines(ResultFile, new[]
            {
                result.Ok ? "OK" : "FAIL",
                result.Message ?? "",
                result.Folder ?? "",
                result.ExePath ?? ""
            });
        }
        catch (Exception ex)
        {
            Log.Error("Install: could not write the result file", ex);
        }
    }

    /// <summary>What the elevated run left behind. Public so removal reads it the same way.</summary>
    public static InstallResult ReadResultFile()
    {
        try
        {
            if (!File.Exists(ResultFile))
            {
                return new InstallResult { Message = "The elevated process left no result behind", Code = "elevated_no_result" };
            }

            var lines = File.ReadAllLines(ResultFile);
            var message = lines.Length > 1 ? lines[1] : "";
            if (lines.Length > 0 && lines[0] == "OK")
            {
                return new InstallResult
                {
                    Ok = true,
                    Message = message,
                    Folder = lines.Length > 2 ? lines[2] : "",
                    ExePath = lines.Length > 3 ? lines[3] : ""
                };
            }

            return new InstallResult { Message = string.IsNullOrWhiteSpace(message) ? "The elevated install failed" : message };
        }
        catch (Exception ex)
        {
            Log.Error("Install: could not read the result file", ex);
            return new InstallResult { Message = "Could not read the result of the elevated install", Code = "elevated_result_unreadable" };
        }
    }

    /// <summary>
    /// Pointer switch only, so it needs no elevation: the version folders are already
    /// on disk and both are readable by the user.
    /// </summary>
    public static InstallResult Rollback(string id)
    {
        try
        {
            var all = InstalledStore.Load();
            if (!all.TryGetValue(id, out var state) || string.IsNullOrEmpty(state.PreviousVersion))
            {
                return new InstallResult { Message = "There is no earlier version to go back to", Code = "no_earlier_version" };
            }

            var folder = VersionFolder(id, state.PreviousVersion);
            if (!Directory.Exists(folder))
            {
                return new InstallResult { Message = $"The earlier version folder is gone: {folder}" };
            }

            var exe = FindExe(folder, id);
            if (exe is null)
            {
                return new InstallResult { Message = "The earlier version folder has no .exe file", Code = "earlier_no_exe" };
            }

            var currentVersion = state.Version;
            Directory.CreateDirectory(PointerFolder);
            SafeFile.WriteAll(PointerFile(id), state.PreviousVersion);

            state.PreviousVersion = currentVersion;
            state.Version = CurrentVersion(id);
            state.Path = exe;
            state.Sha256 = "";
            state.InstalledAt = DateTimeOffset.Now;
            all[id] = state;
            InstalledStore.Save(all);

            Log.Info($"Install: rolled {id} back to {state.Version}");
            return new InstallResult { Ok = true, Message = "Rolled back", Folder = folder, ExePath = exe };
        }
        catch (Exception ex)
        {
            Log.Error($"Rollback failed for {id}", ex);
            return new InstallResult { Message = $"Rollback failed: {ex.Message}" };
        }
    }

    private static string ComputeSha256(string path)
    {
        using var stream = File.OpenRead(path);
        using var sha = SHA256.Create();
        return Convert.ToHexString(sha.ComputeHash(stream)).ToLowerInvariant();
    }

    private static string? FindExe(string folder, string id)
    {
        var files = Directory.GetFiles(folder, "*.exe", SearchOption.AllDirectories);
        if (files.Length == 0) return null;

        var squashedId = id.Replace("-", "", StringComparison.Ordinal).ToLowerInvariant();
        var named = files.FirstOrDefault(f =>
            Path.GetFileNameWithoutExtension(f).Replace("-", "", StringComparison.Ordinal).ToLowerInvariant() == squashedId);
        if (named is not null) return named;

        return files.OrderBy(f => f.Count(c => c == Path.DirectorySeparatorChar)).First();
    }
}

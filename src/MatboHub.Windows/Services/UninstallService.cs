using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace MatboHub.Services;

/// <summary>
/// Takes an app away completely: the files under Program Files (elevated), then everything the
/// Hub and Windows keep about it in the user's own profile - the Start menu entry, the entry in
/// Settings > Apps, the record in installed.json, the version pointer, and any half-finished
/// download. The app's own data folder stays unless it was asked for.
///
/// Called from two places: the Remove button in the Hub, and Settings > Apps > Uninstall, which
/// runs the Hub with --remove.
/// </summary>
public static class UninstallService
{
    public static InstallResult RemoveApp(string id, bool removeDataFolder)
    {
        if (string.IsNullOrWhiteSpace(id)) return new InstallResult { Message = "No app was named", Code = "no_app_named" };

        if (string.Equals(id, "matbo-hub", StringComparison.OrdinalIgnoreCase))
        {
            return new InstallResult
            {
                Message = "The Hub cannot remove itself. Update it, or remove it from Settings > Apps like any other app.", Code = "hub_removes_itself"
            };
        }

        var name = InstalledAppsService.DisplayName(id);

        var files = RemoveFiles(id);
        if (files.Cancelled) return files;
        if (!files.Ok) return files;

        Cleanup(id, name, removeDataFolder);
        Log.Info($"Uninstall: {id} removed, data folder {(removeDataFolder ? "removed" : "kept")}");
        return new InstallResult { Ok = true, Message = $"{name} is gone" };
    }

    /// <summary>
    /// The Program Files half. The helper does it with no prompt when it knows the op; an older
    /// helper, or no helper at all, gets the Hub started elevated for the same work, which costs
    /// one permission prompt and nothing else.
    /// </summary>
    private static InstallResult RemoveFiles(string id)
    {
        if (HelperClient.Supports("uninstall"))
        {
            var reply = HelperClient.Uninstall(id);
            if (reply is not null)
            {
                Log.Info($"Uninstall: the helper answered ok={reply.Ok} {reply.Message}");
                return new InstallResult { Ok = reply.Ok, Message = reply.Message, Folder = reply.Folder };
            }

            Log.Info("Uninstall: the helper stopped answering, asking Windows instead");
        }
        else
        {
            Log.Info("Uninstall: this helper does not know the op yet, asking Windows instead");
        }

        return RequestElevated(id);
    }

    private static InstallResult RequestElevated(string id)
    {
        var exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe) || !exe.EndsWith("MatboHub.exe", StringComparison.OrdinalIgnoreCase))
        {
            return new InstallResult { Message = "Could not find the Hub executable to elevate", Code = "elevate_not_found" };
        }

        try
        {
            if (File.Exists(InstallService.ResultFilePath)) File.Delete(InstallService.ResultFilePath);
        }
        catch (Exception)
        {
            // an old answer is only a fallback, not a reason to stop
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = exe,
            Arguments = $"--uninstall \"{id}\" --state \"{Log.DataDirectory}\"",
            UseShellExecute = true,
            Verb = "runas"
        };

        try
        {
            using var process = Process.Start(startInfo);
            if (process is null) return new InstallResult { Message = "Windows did not start the elevated process", Code = "elevate_not_started" };

            Log.Info($"Uninstall: waiting for the elevated process (pid {process.Id})");
            if (!process.WaitForExit(5 * 60 * 1000))
            {
                return new InstallResult { Message = "The elevated removal did not finish within five minutes", Code = "elevate_timeout" };
            }

            return InstallService.ReadResultFile();
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            Log.Info("Uninstall: the user cancelled the permission prompt");
            return new InstallResult { Cancelled = true, Message = "Cancelled at the Windows permission prompt", Code = "prompt_cancelled" };
        }
        catch (Exception ex)
        {
            Log.Error("Uninstall: the elevated process could not be started", ex);
            return new InstallResult { Message = $"Could not start the removal: {ex.Message}" };
        }
    }

    /// <summary>
    /// Everything in the user's own profile. No elevation needed, and none wanted: the elevated
    /// helper may be running under another account.
    /// </summary>
    private static void Cleanup(string id, string name, bool removeDataFolder)
    {
        ShortcutService.RemoveApp(name);
        InstalledAppsService.Remove(id);

        try
        {
            var installed = InstalledStore.Load();
            var key = "";
            foreach (var pair in installed)
            {
                if (string.Equals(pair.Key, id, StringComparison.OrdinalIgnoreCase))
                {
                    key = pair.Key;
                    break;
                }
            }

            if (!string.IsNullOrEmpty(key) && installed.Remove(key)) InstalledStore.Save(installed);
        }
        catch (Exception ex)
        {
            Log.Warn($"Uninstall: installed.json could not be updated ({ex.Message})");
        }

        TryDeleteFile(Path.Combine(Log.DataDirectory, "pointers", id + ".txt"));

        // An update marker left behind would be checked against a folder that is now gone.
        PendingMarker.Clear(id);

        try
        {
            var downloads = Path.Combine(Log.DataDirectory, "downloads");
            if (Directory.Exists(downloads))
            {
                foreach (var folder in Directory.GetDirectories(downloads, id + "-*"))
                {
                    try
                    {
                        Directory.Delete(folder, true);
                        Log.Info($"Uninstall: removed the leftover download {folder}");
                    }
                    catch (Exception ex)
                    {
                        Log.Warn($"Uninstall: {folder} could not be removed ({ex.Message})");
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Uninstall: the downloads folder could not be checked ({ex.Message})");
        }

        if (!removeDataFolder) return;

        var data = InstalledAppsService.DataFolder(id);
        if (string.IsNullOrEmpty(data) || !Directory.Exists(data))
        {
            Log.Info($"Uninstall: {id} has no data folder to remove");
            return;
        }

        try
        {
            Directory.Delete(data, true);
            Log.Info($"Uninstall: removed the app's data folder {data}");
        }
        catch (Exception ex)
        {
            Log.Warn($"Uninstall: the data folder {data} could not be removed ({ex.Message})");
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex)
        {
            Log.Warn($"Uninstall: {path} could not be removed ({ex.Message})");
        }
    }
}

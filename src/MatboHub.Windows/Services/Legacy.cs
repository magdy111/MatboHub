using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MatboHub.Services;

/// <summary>
/// The one place the old product name still lives. Before 0.1.32 the Hub was called AppsHub,
/// and an upgrade has to find what that build left behind and carry it over, so nobody starts
/// empty. Everything here is quiet and safe to run twice. Nothing else in the app may use the
/// old name: new code reads the new names, and this file moves the old state to them.
/// </summary>
public static class Legacy
{
    // The old names. Kept only here and in the installer's [InstallDelete] list.
    public const string OldDataFolderName = "AppsHub";
    public const string OldRunValue = "AppsHub";
    public const string OldTaskName = "AppsHub\\Helper";
    public const string OldKeyPrefix = "AppsHub.";
    public const string OldInstallFolderName = "AppsHub";
    public const string OldHubId = "appshub";
    public const string OldExeName = "AppsHub.exe";

    /// <summary>
    /// First thing the app does, before the log opens (opening it would create the new folder
    /// and hide that it was missing). When the new data folder is not there and the old one is,
    /// the old one is copied across and then removed. A failed copy leaves the old folder alone
    /// and the next start tries again. Skipped when a state folder was passed on the command
    /// line, because that run is an elevated copy working on someone else's behalf.
    /// </summary>
    public static void MigrateData()
    {
        try
        {
            if (Log.DataDirectoryOverride is not null) return;

            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrEmpty(local)) return;

            var oldDir = Path.Combine(local, OldDataFolderName);
            var newDir = Path.Combine(local, "MatboHub");
            if (!Directory.Exists(oldDir) || Directory.Exists(newDir)) return;

            // Copy into a sibling name first and rename at the end, so a copy that stops half
            // way is never mistaken for a finished migration by the "new folder is absent" test.
            var staging = newDir + ".migrating";
            if (Directory.Exists(staging)) Directory.Delete(staging, true);

            CopyFolder(oldDir, staging);
            FixRecords(staging);
            Directory.Move(staging, newDir);

            try { Directory.Delete(oldDir, true); } catch { /* left behind, harmless: it is never read again */ }
        }
        catch (Exception)
        {
            // The log is not open yet and a migration must never stop the app from starting.
        }
    }

    private static void CopyFolder(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from))
        {
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)), true);
        }

        foreach (var dir in Directory.GetDirectories(from))
        {
            CopyFolder(dir, Path.Combine(to, Path.GetFileName(dir)));
        }
    }

    /// <summary>
    /// The old Hub's own records name a folder that the upgrade removes, so they are dropped
    /// here and the new Hub writes them again on its first start. The records of the other
    /// apps are kept exactly as they are.
    /// </summary>
    private static void FixRecords(string folder)
    {
        // The pointer holds a version number of the old Hub's folder. It would point the new
        // Hub at a version that is not there.
        TryDelete(Path.Combine(folder, "pointers", OldHubId + ".txt"));

        var installed = Path.Combine(folder, "installed.json");
        try
        {
            if (File.Exists(installed))
            {
                var node = JsonNode.Parse(File.ReadAllText(installed)) as JsonObject;
                if (node is not null)
                {
                    foreach (var pair in node)
                    {
                        if (string.Equals(pair.Key, OldHubId, StringComparison.OrdinalIgnoreCase))
                        {
                            node.Remove(pair.Key);
                            break;
                        }
                    }

                    File.WriteAllText(installed, node.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
                }
            }
        }
        catch (Exception) { /* unreadable: the Hub rebuilds the file */ }

        var keys = Path.Combine(folder, "uninstall-keys.json");
        try
        {
            if (File.Exists(keys))
            {
                var list = JsonNode.Parse(File.ReadAllText(keys)) as JsonArray;
                if (list is not null)
                {
                    for (var i = list.Count - 1; i >= 0; i--)
                    {
                        var id = list[i]?.GetValue<string>() ?? "";
                        if (string.Equals(id, OldHubId, StringComparison.OrdinalIgnoreCase)) list.RemoveAt(i);
                    }

                    File.WriteAllText(keys, list.ToJsonString());
                }
            }
        }
        catch (Exception) { /* same */ }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    /// <summary>
    /// The install folder the sibling apps already live in. On a machine that had the old Hub,
    /// Video Assets and the other apps sit under Program Files\AppsHub\apps. Moving them would
    /// break their uninstall entries, shortcuts and records, so that folder stays the root and
    /// only the Hub's own folder inside it changes. A machine that never had it uses MatboHub.
    /// </summary>
    public static string InstallRootName()
    {
        try
        {
            var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            var apps = Path.Combine(pf ?? "", OldInstallFolderName, "apps");
            if (!string.IsNullOrEmpty(pf) && Directory.Exists(apps))
            {
                // Same rule as the installer: the old Hub's own folder alone does not count.
                foreach (var dir in Directory.GetDirectories(apps))
                {
                    if (!string.Equals(Path.GetFileName(dir), OldHubId, StringComparison.OrdinalIgnoreCase))
                    {
                        return OldInstallFolderName;
                    }
                }
            }
        }
        catch (Exception) { }

        return "MatboHub";
    }

    // ---- the app that was called Transfer ------------------------------------------------
    //
    // Transfer is Teleport now. The id changed with the name, and an id is what a machine's
    // records are filed under - its install record, its version pointer, its data folder, the
    // catalog entry. Moving the name alone would leave his jobs looking gone and the app looking
    // newly installed, so the records move with it. Everything here is quiet and safe to run
    // twice: once the new names exist, it does nothing at all.

    public const string OldAppId = "transfer";
    public const string NewAppId = "teleport";
    public const string OldAppDataFolder = "Transfer";
    public const string NewAppDataFolder = "Teleport";

    /// <summary>Carries the renamed app across, on this machine's real folders.</summary>
    public static void MigrateRenamedApp()
    {
        // An elevated install child works on someone else's behalf and must not migrate here.
        if (Log.DataDirectoryOverride is not null) return;

        MigrateRenamedApp(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Log.DataDirectory);
    }

    /// <summary>
    /// The same migration with the two folders named, so it can be run against a copy of a real
    /// machine's state before it is ever run on one.
    /// </summary>
    public static void MigrateRenamedApp(string localAppData, string dataDirectory)
    {
        try
        {
            MoveDataFolder(localAppData);
            MoveInstallRecord(dataDirectory);
            MovePointer(dataDirectory);
        }
        catch (Exception)
        {
            // A migration must never stop the Hub from starting. The next start tries again.
        }
    }

    /// <summary>
    /// The app's own data folder: its queue, its window position, its settings. Copied to a
    /// sibling name and renamed at the end, so a copy that stops half way is never mistaken for
    /// a finished one. The old folder is left where it is: the app it belongs to may still be
    /// running from it, and a job it is writing is worth more than a tidy disk.
    /// </summary>
    private static void MoveDataFolder(string localAppData)
    {
        if (string.IsNullOrEmpty(localAppData)) return;

        var oldDir = Path.Combine(localAppData, OldAppDataFolder);
        var newDir = Path.Combine(localAppData, NewAppDataFolder);
        if (!Directory.Exists(oldDir) || Directory.Exists(newDir)) return;

        var staging = newDir + ".migrating";
        if (Directory.Exists(staging)) Directory.Delete(staging, true);

        CopyFolder(oldDir, staging);
        Directory.Move(staging, newDir);
        Log.Info("Legacy: the renamed app's data folder was carried across");
    }

    /// <summary>
    /// The Hub's record of the app: what version is installed and where it was put. The record
    /// moves to the new id with its values untouched, so the Hub reads it as the same install
    /// rather than as an app that is not there.
    /// </summary>
    private static void MoveInstallRecord(string dataDirectory)
    {
        var path = Path.Combine(dataDirectory, "installed.json");
        if (!File.Exists(path)) return;

        var node = JsonNode.Parse(File.ReadAllText(path)) as JsonObject;
        if (node is null) return;

        var oldKey = node.Select(p => p.Key)
            .FirstOrDefault(k => string.Equals(k, OldAppId, StringComparison.OrdinalIgnoreCase));
        if (oldKey is null) return;

        // A record already under the new id is the newer truth; it wins.
        if (node.Any(p => string.Equals(p.Key, NewAppId, StringComparison.OrdinalIgnoreCase))) return;

        var value = node[oldKey]?.DeepClone();
        node.Remove(oldKey);
        if (value is not null) node[NewAppId] = value;

        File.WriteAllText(path, node.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        Log.Info("Legacy: the renamed app's install record moved to its new id");
    }

    /// <summary>The version pointer the Hub reads to know which folder is current.</summary>
    private static void MovePointer(string dataDirectory)
    {
        var folder = Path.Combine(dataDirectory, "pointers");
        var oldPointer = Path.Combine(folder, OldAppId + ".txt");
        var newPointer = Path.Combine(folder, NewAppId + ".txt");
        if (!File.Exists(oldPointer) || File.Exists(newPointer)) return;

        Directory.CreateDirectory(folder);
        File.Move(oldPointer, newPointer);
        Log.Info("Legacy: the renamed app's version pointer moved to its new id");
    }

    /// <summary>
    /// The version folder a renamed app's earlier build sits in, or null. Nothing is moved: the
    /// new build installs into its own folder and this stops mattering, but until then the copy
    /// already on the machine still has to be launchable.
    /// </summary>
    public static string? OldVersionFolder(string id, string version)
    {
        try
        {
            if (!string.Equals(id, NewAppId, StringComparison.OrdinalIgnoreCase)) return null;

            var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            if (string.IsNullOrEmpty(programFiles)) return null;

            var folder = Path.Combine(programFiles, InstallRootName(), "apps", OldAppId, version);
            return Directory.Exists(folder) ? folder : null;
        }
        catch (Exception)
        {
            return null;
        }
    }
}

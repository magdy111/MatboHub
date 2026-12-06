using System.Text.Json.Nodes;

namespace HubLogic;

/// <summary>
/// The Transfer to Teleport migration, run against a copy of the folders a real machine would
/// have - which is what has to be proved before it is ever allowed near his.
///
/// What it must do: carry the data folder, the install record and the version pointer to the new
/// id. What it must not do: delete the old data folder, overwrite a newer record, or fail a
/// second time round.
/// </summary>
public static class RenameMigrationTests
{
    private static string Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    public static void All()
    {
        T.Run("rename: a real machine's folders move to the new id and the old data stays", () =>
        {
            var local = T.TempDir("rename-local");
            var data = T.TempDir("rename-data");

            Write(Path.Combine(local, "Transfer", "queue.json"), "{\"jobs\":[1,2,3]}");
            Write(Path.Combine(local, "Transfer", "window.json"), "{\"x\":10}");
            Write(Path.Combine(data, "installed.json"), "{\"transfer\":{\"version\":\"1.0.5\",\"folder\":\"C:\\\\x\"}}");
            Write(Path.Combine(data, "pointers", "transfer.txt"), "1.0.5");

            MatboHub.Services.Legacy.MigrateRenamedApp(local, data);

            T.True(File.Exists(Path.Combine(local, "Teleport", "queue.json")), "the queue came across");
            T.True(File.Exists(Path.Combine(local, "Teleport", "window.json")), "the window position came across");
            T.True(Directory.Exists(Path.Combine(local, "Transfer")), "the old data folder is left where it was");

            var record = JsonNode.Parse(File.ReadAllText(Path.Combine(data, "installed.json")))!.AsObject();
            T.True(record.ContainsKey("teleport"), "the install record moved to the new id");
            T.True(!record.ContainsKey("transfer"), "the old id is gone from the record");
            T.Eq("1.0.5", record["teleport"]!["version"]!.GetValue<string>(), "the version is untouched");

            T.True(File.Exists(Path.Combine(data, "pointers", "teleport.txt")), "the pointer moved");
            T.True(!File.Exists(Path.Combine(data, "pointers", "transfer.txt")), "the old pointer is gone");
        });

        T.Run("rename: running it again changes nothing", () =>
        {
            var local = T.TempDir("rename-local2");
            var data = T.TempDir("rename-data2");

            Write(Path.Combine(local, "Transfer", "queue.json"), "{\"jobs\":[]}");
            Write(Path.Combine(data, "installed.json"), "{\"transfer\":{\"version\":\"1.0.5\"}}");

            MatboHub.Services.Legacy.MigrateRenamedApp(local, data);
            var first = File.ReadAllText(Path.Combine(data, "installed.json"));
            MatboHub.Services.Legacy.MigrateRenamedApp(local, data);
            var second = File.ReadAllText(Path.Combine(data, "installed.json"));

            T.Eq(first, second, "the record after a second run is the record after the first");
            T.True(Directory.Exists(Path.Combine(local, "Teleport")), "the new folder is still there");
        });

        T.Run("rename: a record already under the new id wins", () =>
        {
            var local = T.TempDir("rename-local3");
            var data = T.TempDir("rename-data3");

            Write(Path.Combine(data, "installed.json"),
                "{\"transfer\":{\"version\":\"1.0.5\"},\"teleport\":{\"version\":\"2.0.0\"}}");

            MatboHub.Services.Legacy.MigrateRenamedApp(local, data);

            var record = JsonNode.Parse(File.ReadAllText(Path.Combine(data, "installed.json")))!.AsObject();
            T.Eq("2.0.0", record["teleport"]!["version"]!.GetValue<string>(), "the newer record is not overwritten");
        });

        T.Run("rename: nothing to migrate is not an error", () =>
        {
            var local = T.TempDir("rename-local4");
            var data = T.TempDir("rename-data4");

            MatboHub.Services.Legacy.MigrateRenamedApp(local, data);

            T.True(!Directory.Exists(Path.Combine(local, "Teleport")), "no old folder, no new folder");
        });

        T.Run("rename: a half-written staging folder is not mistaken for a finished one", () =>
        {
            var local = T.TempDir("rename-local5");
            var data = T.TempDir("rename-data5");

            Write(Path.Combine(local, "Transfer", "queue.json"), "{\"jobs\":[9]}");
            Write(Path.Combine(local, "Teleport.migrating", "stale.txt"), "left from a stopped copy");

            MatboHub.Services.Legacy.MigrateRenamedApp(local, data);

            T.True(File.Exists(Path.Combine(local, "Teleport", "queue.json")), "the real data came across");
            T.True(!File.Exists(Path.Combine(local, "Teleport", "stale.txt")), "the stopped copy was not kept");
        });
    }
}

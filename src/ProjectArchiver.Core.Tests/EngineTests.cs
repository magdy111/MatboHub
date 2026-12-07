using ProjectArchiver.Core;
using Xunit;

namespace ProjectArchiver.Core.Tests;

public class EngineTests
{
    [Fact]
    public async Task Scan_archive_restore_round_trip()
    {
        var root = Fixtures.NewFolder();
        var sample = SampleProject.Make(Path.Combine(root, "src"));

        var scan = await ArchiveEngine.ScanAsync(sample.Project);
        Assert.Equal(304, scan.Used);
        Assert.Equal(40, scan.NotUsed);
        Assert.Equal(4, scan.Missing);
        Assert.Equal("prproj", scan.Kind);
        Assert.Equal("Premiere Pro", scan.App);

        var zip = Path.Combine(root, "out.zip");
        var archive = await ArchiveEngine.ArchiveAsync(sample.Project, zip);
        Assert.Equal(300, archive.Files);
        Assert.Equal(4, archive.Missing.Count);
        Assert.NotNull(archive.Verified);
        Assert.True(archive.Verified!.Ok);
        Assert.True(File.Exists(zip));

        var dest = Path.Combine(root, "restored");
        var restore = await ArchiveEngine.RestoreAsync(zip, dest);
        Assert.Equal("done", restore.Status);
        Assert.Equal(300, restore.Written);
        Assert.Equal(0, restore.Skipped);

        // the relinked copy points into the new folder, and the project reads back the same way
        var rescan = await ArchiveEngine.ScanAsync(restore.Project!);
        Assert.Equal(4, rescan.Missing);
        Assert.Equal(304, rescan.Used);
        Assert.All(rescan.Files.Where(f => !f.Missing), f => Assert.StartsWith(dest, f.Path));

        // the untouched original is kept beside the relinked copy
        Assert.True(File.Exists(restore.Original));
        Assert.Equal(File.ReadAllBytes(sample.Project), File.ReadAllBytes(restore.Original!));
        Assert.True(File.Exists(Path.Combine(dest, "Media-map.txt")));

        // a second restore writes nothing and says what is in the way
        var again = await ArchiveEngine.RestoreAsync(zip, dest);
        Assert.Equal("conflicts", again.Status);
        Assert.NotEmpty(again.Conflicts);
        Assert.Equal(0, again.Written);

        // an altered media file is a conflict, and nothing is written over it
        var media = rescan.Files.First(f => !f.Missing).Path;
        File.WriteAllText(media, "different");
        var altered = await ArchiveEngine.RestoreAsync(zip, dest);
        Assert.Equal("conflicts", altered.Status);
        Assert.Contains(media, altered.Conflicts);
        Assert.Equal("different", File.ReadAllText(media));

        // keep-both leaves it alone and writes the archive's copy beside it
        var keepBoth = await ArchiveEngine.RestoreAsync(zip, dest, "keep-both");
        Assert.Equal("done", keepBoth.Status);
        Assert.Equal("different", File.ReadAllText(media));
        Assert.True(Directory.GetFiles(Path.GetDirectoryName(media)!).Length > 1);

        // a corrupted archive is caught by the hash, not by luck
        var bytes = File.ReadAllBytes(zip);
        bytes[5000] ^= 0xff;
        var bad = Path.Combine(root, "bad.zip");
        File.WriteAllBytes(bad, bytes);
        var verify = await ArchiveEngine.VerifyAsync(bad);
        Assert.False(verify.Ok);
        Assert.NotEmpty(verify.Bad);
    }

    [Fact]
    public async Task Compressed_archive_is_still_an_archive()
    {
        var root = Fixtures.NewFolder();
        var sample = SampleProject.Make(Path.Combine(root, "src"), clips: 20, unused: 2, missing: 1);
        var zip = Path.Combine(root, "out.zip");

        var archive = await ArchiveEngine.ArchiveAsync(sample.Project, zip, level: 9);
        Assert.Equal(9, archive.Level);
        Assert.True(archive.Verified!.Ok);
        Assert.Equal(20, archive.Files);

        var dest = Path.Combine(root, "restored");
        var restore = await ArchiveEngine.RestoreAsync(zip, dest);
        Assert.Equal("done", restore.Status);
        Assert.Equal(File.ReadAllBytes(sample.Project), File.ReadAllBytes(restore.Original!));
    }

    [Fact]
    public async Task A_file_that_is_not_a_project_is_refused()
    {
        var root = Fixtures.NewFolder();
        var junk = Path.Combine(root, "notes.txt");
        File.WriteAllText(junk, "this is not a project");

        var error = await Assert.ThrowsAsync<ArchiveException>(() => ArchiveEngine.ScanAsync(junk));
        Assert.Equal("UNKNOWN_FORMAT", error.Code);
    }

    [Fact]
    public async Task A_killed_run_leaves_nothing_and_the_next_one_cleans_up()
    {
        var root = Fixtures.NewFolder();
        var sample = SampleProject.Make(Path.Combine(root, "src"), clips: 5, unused: 0, missing: 0);
        var outDir = Path.Combine(root, "out");
        Directory.CreateDirectory(outDir);

        // what a run killed mid-write leaves behind
        var part = Path.Combine(outDir, "Project.pa.zip.part");
        File.WriteAllBytes(part, new byte[4096]);

        var zip = Path.Combine(outDir, "Project.pa.zip");
        var archive = await ArchiveEngine.ArchiveAsync(sample.Project, zip);
        Assert.True(archive.Verified!.Ok);
        Assert.False(File.Exists(part));
        Assert.True(File.Exists(zip));
    }

    [Fact]
    public async Task A_failed_archive_leaves_no_part_file()
    {
        var root = Fixtures.NewFolder();
        var sample = SampleProject.Make(Path.Combine(root, "src"), clips: 3, unused: 0, missing: 0);

        // a destination folder that does not exist
        var zip = Path.Combine(root, "no-such-folder", "out.zip");
        await Assert.ThrowsAnyAsync<Exception>(() => ArchiveEngine.ArchiveAsync(sample.Project, zip));

        var leftovers = Directory.Exists(Path.GetDirectoryName(zip))
            ? Directory.GetFiles(Path.GetDirectoryName(zip)!, "*.part")
            : Array.Empty<string>();
        Assert.Empty(leftovers);
    }

    /// <summary>
    /// The window offers three compression steps, so all three have to be real: each one is
    /// archived, verified, restored, and its media compared with the source.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    [InlineData(9)]
    public async Task Every_compression_step_round_trips_the_same_files(int level)
    {
        var root = Fixtures.NewFolder();
        var sample = SampleProject.Make(Path.Combine(root, "src"), clips: 6, unused: 1, missing: 1);

        var zip = Path.Combine(root, $"out-{level}.zip");
        var archive = await ArchiveEngine.ArchiveAsync(sample.Project, zip, level);
        Assert.Equal(level, archive.Level);
        Assert.Equal(6, archive.Files);
        Assert.True(archive.Verified!.Ok);

        var dest = Path.Combine(root, $"restored-{level}");
        var restore = await ArchiveEngine.RestoreAsync(zip, dest);
        Assert.Equal("done", restore.Status);
        Assert.Equal(6, restore.Written);

        var restored = Directory.GetFiles(dest, "*", SearchOption.AllDirectories)
            .Where(f => !f.EndsWith(".prproj", StringComparison.OrdinalIgnoreCase))
            .ToList();
        var media = restored.Where(f => Path.GetFileName(f) != "Media-map.txt").ToList();
        Assert.Equal(6, media.Count);
        foreach (var path in sample.Used)
        {
            var name = Path.GetFileName(path);
            var match = media.FirstOrDefault(f => Path.GetFileName(f) == name);
            Assert.True(match != null, name + " was not restored");
            Assert.Equal(new FileInfo(path).Length, new FileInfo(match!).Length);
        }

        // The report that names what was missing travels with the archive at every level.
        Assert.Contains(restored, f => Path.GetFileName(f) == "Media-map.txt");
    }
}

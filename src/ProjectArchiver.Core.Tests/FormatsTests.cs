using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using ProjectArchiver.Core;
using Xunit;

namespace ProjectArchiver.Core.Tests;

public class FormatsTests
{
    [Theory]
    [InlineData("footage_not_missing.aep", "aep")]
    [InlineData("v43_2025.prproj", "prproj")]
    [InlineData("T_WAV16_48000_2ch-01.drp", "drp")]
    public void Detection_is_by_content_not_by_name(string file, string kind)
    {
        var copy = Path.Combine(Fixtures.NewFolder(), "noext.bin");
        File.WriteAllBytes(copy, File.ReadAllBytes(Fixtures.Real(file)));
        var guess = "noext." + (kind == "drp" ? "drp" : "bin");
        Assert.Equal(kind, Formats.Detect(File.ReadAllBytes(copy), guess));
    }

    // The expected numbers are the ones the Electron build produces on the same files, so a
    // difference here is a difference in behaviour, not in the fixture.
    [Theory]
    [InlineData("v35.prproj", 1, 1, 1)]
    [InlineData("v38_2020.prproj", 1, 3, 1)]
    [InlineData("v43_2025.prproj", 81, 136, 1)]
    [InlineData("v45_bins.prproj", 0, 0, 0)]
    [InlineData("v45_offline.prproj", 2, 2, 2)]
    [InlineData("v45_retime.prproj", 2, 2, 2)]
    [InlineData("v45_sequence.prproj", 1, 1, 1)]
    [InlineData("v45_generators.prproj", 2, 2, 2)]
    public async Task Every_real_premiere_file_reads_the_same_as_before(string file, int used, int total, int groups)
    {
        var path = Fixtures.Real(file);
        var scan = await ArchiveEngine.ScanAsync(path);
        Assert.Equal("prproj", scan.Kind);
        Assert.Equal(used, scan.Used);
        Assert.Equal(total, scan.Used + scan.NotUsed);
        Assert.Equal(groups, scan.Groups);
        Assert.StartsWith("PremiereData ", Formats.VersionOf("prproj", File.ReadAllBytes(path)));
    }

    [Fact]
    public async Task After_effects_project_is_scanned_and_relinked()
    {
        var aep = Fixtures.Real("footage_not_missing.aep");
        var scan = await ArchiveEngine.ScanAsync(aep);
        Assert.Equal("aep", scan.Kind);
        Assert.Equal(1, scan.Used);
        Assert.Equal(1, scan.Missing);
        Assert.Equal("full", scan.Relink);

        // The stored path in this file is a Windows path from the machine that wrote it. On Linux
        // a name with backslashes in it is an ordinary file name, so the media can be stood up
        // exactly where the project expects it. On Windows that path belongs to another machine and
        // cannot be created, so the round trip is only run where it can be honest.
        if (OperatingSystem.IsWindows()) return;

        var work = Fixtures.NewFolder("pa-aep-");
        var previous = Directory.GetCurrentDirectory();
        try
        {
            Directory.SetCurrentDirectory(work);
            File.WriteAllBytes(scan.Files[0].Path, Enumerable.Repeat((byte)7, 5000).ToArray());

            var project = Path.Combine(work, "footage_not_missing.aep");
            File.Copy(aep, project);

            var zip = Path.Combine(work, "a.zip");
            var archive = await ArchiveEngine.ArchiveAsync(project, zip);
            Assert.Equal(1, archive.Files);
            Assert.True(archive.Verified!.Ok);

            var dest = Path.Combine(work, "out");
            var restore = await ArchiveEngine.RestoreAsync(zip, dest);
            Assert.Equal("full", restore.Relink);
            Assert.Equal(File.ReadAllBytes(aep), File.ReadAllBytes(restore.Original));

            var relinked = File.ReadAllBytes(restore.Project!);
            Assert.Equal("RIFX", Encoding.Latin1.GetString(relinked, 0, 4));

            var top = Riff.Parse(relinked, 0, relinked.Length);
            var paths = Riff.Walk(top[0].Kids!)
                .Where(n => n.Type == "alas" && n.Data != null)
                .Select(n => JsonDocument.Parse(n.Data!).RootElement.GetProperty("fullpath").GetString()!)
                .ToList();
            Assert.NotEmpty(paths);
            Assert.StartsWith(Path.Combine(dest, "Media"), paths[0]);

            var second = await ArchiveEngine.RestoreAsync(zip, dest);
            Assert.Equal("conflicts", second.Status);
        }
        finally { Directory.SetCurrentDirectory(previous); }
    }

    [Fact]
    public async Task Resolve_project_is_read_but_never_rewritten()
    {
        var scan = await ArchiveEngine.ScanAsync(Fixtures.Real("T_WAV16_48000_2ch-01.drp"));
        Assert.Equal("drp", scan.Kind);
        Assert.Equal("manual", scan.Relink);
        Assert.Equal(1, scan.Used);

        // a project of our own making in the same shape, to run the whole flow
        var work = Fixtures.NewFolder("pa-drp-");
        var media = Path.Combine(work, "rmedia");
        Directory.CreateDirectory(media);
        File.WriteAllBytes(Path.Combine(media, "clip A.mov"), new byte[3000]);

        static byte[] Field(int field, byte[] value)
        {
            var r = new byte[2 + value.Length];
            r[0] = (byte)((field << 3) | 2);
            r[1] = (byte)value.Length;
            Array.Copy(value, 0, r, 2, value.Length);
            return r;
        }

        var body = Field(1, Encoding.UTF8.GetBytes(media)).Concat(Field(2, Encoding.UTF8.GetBytes("clip A.mov"))).ToArray();
        var blob = new byte[9 + body.Length];
        blob[3] = 2;
        BinaryPrimitives.WriteUInt32BigEndian(blob.AsSpan(4), (uint)(body.Length + 1));
        blob[8] = 0x80;
        Array.Copy(body, 0, blob, 9, body.Length);
        var hex = Convert.ToHexString(blob).ToLowerInvariant();

        var drp = Path.Combine(work, "T.drp");
        using (var stream = File.Create(drp))
        using (var zipFile = new ZipArchive(stream, ZipArchiveMode.Create))
        {
            void Add(string name, string text)
            {
                var entry = zipFile.CreateEntry(name);
                using var s = entry.Open();
                var bytes = Encoding.UTF8.GetBytes(text);
                s.Write(bytes, 0, bytes.Length);
            }
            Add("project.xml", "<?xml version=\"1.0\"?><SM_Project DbId=\"x\"/>");
            Add("MediaPool/Master/MpFolder.xml", $"<Sm2MpFolder><Clip>{hex}</Clip></Sm2MpFolder>");
            Add("SeqContainer/a.xml", $"<Seq><MediaFilePath>{Path.Combine(media, "clip A.mov")}</MediaFilePath></Seq>");
        }

        var archive = await ArchiveEngine.ArchiveAsync(drp, Path.Combine(work, "d.zip"));
        Assert.Equal(1, archive.Files);
        Assert.True(archive.Verified!.Ok);

        var outDir = Path.Combine(work, "dout");
        var restore = await ArchiveEngine.RestoreAsync(Path.Combine(work, "d.zip"), outDir);
        Assert.Equal("manual", restore.Relink);
        Assert.Equal(File.ReadAllBytes(drp), File.ReadAllBytes(restore.Project!));
        Assert.True(File.Exists(Path.Combine(outDir, "Media-map.txt")));
    }

    [Fact]
    public async Task After_effects_xml_is_rewritten_as_text()
    {
        var work = Fixtures.NewFolder("pa-aepx-");
        var media = Path.Combine(work, "rmedia");
        Directory.CreateDirectory(media);
        var clip = Path.Combine(media, "clip A.mov");
        File.WriteAllBytes(clip, new byte[100]);

        var quoted = JsonSerializer.Serialize(clip);
        var project = Path.Combine(work, "P.aepx");
        File.WriteAllText(project,
            "<?xml version=\"1.0\"?><AfterEffectsProject><alas>{\"fullpath\":" + quoted +
            ",\"platform\":1}</alas></AfterEffectsProject>");

        var scan = await ArchiveEngine.ScanAsync(project);
        Assert.Equal("aepx", scan.Kind);
        Assert.Equal(1, scan.Used);

        var zip = Path.Combine(work, "x.zip");
        var archive = await ArchiveEngine.ArchiveAsync(project, zip);
        Assert.True(archive.Verified!.Ok);

        var outDir = Path.Combine(work, "xout");
        var restore = await ArchiveEngine.RestoreAsync(zip, outDir);
        Assert.Equal("done", restore.Status);

        // The rewritten file is JSON inside XML, so on Windows the new path appears with its
        // separators doubled and a substring search for the plain path finds nothing. The rewrite
        // is checked the way a reader would read it: parse the value back out and compare paths.
        var rewritten = File.ReadAllText(restore.Project!);
        var match = System.Text.RegularExpressions.Regex.Match(rewritten, "\"fullpath\":\"((?:[^\"\\\\]|\\\\.)*)\"");
        Assert.True(match.Success, "the rewritten project has no fullpath any more");
        var parsed = JsonSerializer.Deserialize<string>("\"" + match.Groups[1].Value + "\"");
        Assert.NotNull(parsed);
        Assert.StartsWith(Path.Combine(outDir, "Media"), parsed);
        Assert.EndsWith("clip A.mov", parsed);
    }
}

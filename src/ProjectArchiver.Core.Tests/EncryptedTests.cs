using System.Text;
using ProjectArchiver.Core;
using Xunit;

namespace ProjectArchiver.Core.Tests;

public class EncryptedTests
{
    [Fact]
    public async Task A_protected_archive_is_a_container_that_needs_its_password()
    {
        var root = Fixtures.NewFolder();
        var sample = SampleProject.Make(Path.Combine(root, "src"), clips: 6, unused: 1, missing: 1);
        var zip = Path.Combine(root, "Secret.pa.zip");
        var tempBefore = Directory.GetFiles(Path.GetTempPath(), "pa-*.zip").Length;

        var archive = await ArchiveEngine.ArchiveProtectedAsync(sample.Project, zip, "correct horse");
        Assert.Equal(6, archive.Files);
        Assert.True(archive.Verified!.Ok);
        Assert.True(EncryptedArchive.IsEncrypted(zip));
        Assert.Equal("PAENC1\r\n", Encoding.Latin1.GetString(File.ReadAllBytes(zip), 0, 8));

        // the plain archive does not survive the run, not even as a part file
        Assert.Empty(Directory.GetFiles(root, "*.part"));

        // the password is asked for, and a wrong one is refused rather than half-restored
        var none = await Assert.ThrowsAsync<ArchiveException>(
            () => ArchiveEngine.RestoreAsync(zip, Path.Combine(root, "a")));
        Assert.Equal("PASSWORD_REQUIRED", none.Code);

        var wrong = await Assert.ThrowsAsync<ArchiveException>(
            () => ArchiveEngine.RestoreAsync(zip, Path.Combine(root, "a"), password: "wrong horse"));
        Assert.Equal("PASSWORD_WRONG", wrong.Code);
        Assert.False(Directory.Exists(Path.Combine(root, "a", "Media")));

        // the right one restores what was archived
        var restore = await ArchiveEngine.RestoreAsync(zip, Path.Combine(root, "out"), password: "correct horse");
        Assert.Equal("done", restore.Status);
        Assert.Equal(6, restore.Written);
        Assert.Equal(File.ReadAllBytes(sample.Project), File.ReadAllBytes(restore.Original!));

        // and the checks work through the container too
        var verify = await ArchiveEngine.VerifyAsync(zip, password: "correct horse");
        Assert.True(verify.Ok);
        Assert.Equal(6, verify.Checked);

        var manifest = await ArchiveEngine.ReadManifestAsync(zip, password: "correct horse");
        Assert.Equal(6, manifest.Media.Count);

        // nothing decrypted was left in the temp folder
        Assert.Equal(tempBefore, Directory.GetFiles(Path.GetTempPath(), "pa-*.zip").Length);
    }

    [Fact]
    public async Task A_cut_or_altered_container_does_not_open()
    {
        var root = Fixtures.NewFolder();
        var sample = SampleProject.Make(Path.Combine(root, "src"), clips: 4, unused: 0, missing: 0);
        var zip = Path.Combine(root, "p.zip");
        await ArchiveEngine.ArchiveProtectedAsync(sample.Project, zip, "pw");
        var bytes = File.ReadAllBytes(zip);

        // the tail cut off: the terminator chunk is gone, so the container cannot claim to be whole
        var cut = Path.Combine(root, "cut.zip");
        File.WriteAllBytes(cut, bytes[..^20]);
        var cutError = await Assert.ThrowsAsync<ArchiveException>(
            () => ArchiveEngine.RestoreAsync(cut, Path.Combine(root, "cut-out"), password: "pw"));
        Assert.Equal("CORRUPT", cutError.Code);

        // one byte changed in the middle: the chunk it belongs to fails its tag
        var flipped = (byte[])bytes.Clone();
        flipped[bytes.Length / 2] ^= 0xFF;
        var tampered = Path.Combine(root, "tampered.zip");
        File.WriteAllBytes(tampered, flipped);
        var tamperedError = await Assert.ThrowsAsync<ArchiveException>(
            () => ArchiveEngine.RestoreAsync(tampered, Path.Combine(root, "t-out"), password: "pw"));
        Assert.Equal("PASSWORD_WRONG", tamperedError.Code);

        // a plain archive is still a plain archive, and still opens with no password
        var plain = Path.Combine(root, "plain.zip");
        await ArchiveEngine.ArchiveAsync(sample.Project, plain);
        Assert.False(EncryptedArchive.IsEncrypted(plain));
        var restore = await ArchiveEngine.RestoreAsync(plain, Path.Combine(root, "plain-out"));
        Assert.Equal("done", restore.Status);
    }
}

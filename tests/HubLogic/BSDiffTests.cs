namespace HubLogic;

/// <summary>
/// The binary diff a patch update is built on. What matters here is that a patch always rebuilds
/// the new file exactly, from the old one, and that it is small when the two files are close -
/// a patch that is correct but no smaller than the file it replaces is not worth shipping.
/// </summary>
public static class BSDiffTests
{
    private static byte[] Pattern(int length, int seed)
    {
        // Real enough to diff: runs, repeats and noise, not pure random bytes.
        var data = new byte[length];
        var state = (uint)(seed * 2654435761u + 1);
        for (var i = 0; i < length; i++)
        {
            state = state * 1664525u + 1013904223u;
            data[i] = (byte)((i / 37) % 5 == 0 ? (state >> 24) : (byte)(i * 7 + seed));
        }
        return data;
    }

    public static void All()
    {
        T.Run("bsdiff: the same file twice patches to nothing and rebuilds it", () =>
        {
            var file = Pattern(120_000, 1);
            var patch = MatboHub.Services.BSDiff.Diff(file, file);
            var result = MatboHub.Services.BSDiff.Patch(file, patch);

            T.True(result.SequenceEqual(file), "the rebuilt file is the original");
            T.True(patch.Length < 2000, $"an unchanged file should patch to almost nothing, got {patch.Length} bytes");
        });

        T.Run("bsdiff: one changed byte rebuilds the whole file and costs almost nothing", () =>
        {
            var oldFile = Pattern(200_000, 2);
            var newFile = (byte[])oldFile.Clone();
            newFile[123_456] = (byte)(newFile[123_456] + 1);

            var patch = MatboHub.Services.BSDiff.Diff(oldFile, newFile);
            var result = MatboHub.Services.BSDiff.Patch(oldFile, patch);

            T.True(result.SequenceEqual(newFile), "the rebuilt file matches");
            T.True(patch.Length < 2000, $"one byte changed should be a tiny patch, got {patch.Length}");
        });

        T.Run("bsdiff: an inserted block is carried as the extra stream and the rest still matches", () =>
        {
            var oldFile = Pattern(150_000, 3);
            var inserted = Pattern(900, 4);
            var newFile = oldFile.Take(70_000).Concat(inserted).Concat(oldFile.Skip(70_000)).ToArray();

            var patch = MatboHub.Services.BSDiff.Diff(oldFile, newFile);
            var result = MatboHub.Services.BSDiff.Patch(oldFile, patch);

            T.True(result.SequenceEqual(newFile), "the rebuilt file matches");
            T.True(patch.Length < inserted.Length + 6000, $"the patch should be about the inserted block, got {patch.Length}");
        });

        T.Run("bsdiff: a file that grew from nothing and a file that shrank to nothing both rebuild", () =>
        {
            var content = Pattern(30_000, 5);

            var fromEmpty = MatboHub.Services.BSDiff.Diff(Array.Empty<byte>(), content);
            T.True(MatboHub.Services.BSDiff.Patch(Array.Empty<byte>(), fromEmpty).SequenceEqual(content), "empty to full");

            var toEmpty = MatboHub.Services.BSDiff.Diff(content, Array.Empty<byte>());
            T.True(MatboHub.Services.BSDiff.Patch(content, toEmpty).Length == 0, "full to empty");
        });

        T.Run("bsdiff: an unrelated file still rebuilds, it just costs the whole file", () =>
        {
            var oldFile = Pattern(40_000, 6);
            var newFile = Pattern(40_000, 7);

            var patch = MatboHub.Services.BSDiff.Diff(oldFile, newFile);
            T.True(MatboHub.Services.BSDiff.Patch(oldFile, patch).SequenceEqual(newFile), "the rebuilt file matches");
            T.True(patch.Length < newFile.Length + 200, $"a patch is never bigger than the file plus its header, got {patch.Length}");
        });

        T.Run("bsdiff: a file over the diff limit travels whole and still rebuilds", () =>
        {
            var oldFile = Pattern(1000, 8);
            var newFile = Pattern(MatboHub.Services.BSDiff.MaxDiffFile + 5000, 9);

            var patch = MatboHub.Services.BSDiff.Diff(oldFile, newFile);
            T.True(MatboHub.Services.BSDiff.Patch(oldFile, patch).SequenceEqual(newFile), "the rebuilt file matches");
        });

        T.Run("bsdiff: the same two files always give the same patch", () =>
        {
            var oldFile = Pattern(50_000, 10);
            var newFile = Pattern(50_000, 11);

            var first = MatboHub.Services.BSDiff.Diff(oldFile, newFile);
            var second = MatboHub.Services.BSDiff.Diff(oldFile, newFile);
            T.True(first.SequenceEqual(second), "two runs agree byte for byte");
        });

        T.Run("bsdiff: a patch that is not ours is refused before it is applied", () =>
        {
            var file = Pattern(5000, 12);
            var patch = MatboHub.Services.BSDiff.Diff(file, Pattern(5000, 13));

            T.True(MatboHub.Services.BSDiff.LooksLikePatch(patch), "our own patch is recognised");

            var foreign = (byte[])patch.Clone();
            foreign[0] = (byte)'X';
            T.True(!MatboHub.Services.BSDiff.LooksLikePatch(foreign), "a foreign patch is not");

            var threw = false;
            try { MatboHub.Services.BSDiff.Patch(file, foreign); }
            catch (InvalidDataException) { threw = true; }
            T.True(threw, "applying a foreign patch throws instead of returning rubbish");
        });

        T.Run("bsdiff: a truncated patch is refused", () =>
        {
            var file = Pattern(20_000, 14);
            var patch = MatboHub.Services.BSDiff.Diff(file, Pattern(20_000, 15));
            var cut = patch.Take(patch.Length / 2).ToArray();

            var threw = false;
            try { MatboHub.Services.BSDiff.Patch(file, cut); }
            catch (Exception) { threw = true; }
            T.True(threw, "a half-downloaded patch cannot produce a file");
        });
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace MatboHub.Services;

/// <summary>
/// The binary diff behind a patch update: one file's bytes against the same file's bytes in the
/// next version, in the shape bsdiff uses (a control list, a diff stream and an extra stream),
/// with the three streams deflated instead of bzip2 so nothing outside the framework is needed.
///
/// The same code makes a patch and applies one, and the tests run both against each other: a
/// patch that only works on the file it was built from is worse than no patch at all, so the
/// applier checks the size it produced and the caller checks the hash of the result.
///
/// A file larger than <see cref="MaxDiffFile"/> is stored whole inside the patch rather than
/// diffed. Nothing that big changes between two of our releases, and a suffix sort of it would
/// cost more memory than the download it saves.
/// </summary>
public static class BSDiff
{
    /// <summary>"MDLT": Matbo Delta. A patch with another magic is not ours and is refused.</summary>
    private static readonly byte[] Magic = { (byte)'M', (byte)'D', (byte)'L', (byte)'T' };

    private const int Version = 1;

    /// <summary>Above this, a file travels whole inside the patch instead of being diffed.</summary>
    public const int MaxDiffFile = 8 * 1024 * 1024;

    /// <summary>Builds the patch that turns <paramref name="oldData"/> into <paramref name="newData"/>.</summary>
    public static byte[] Diff(byte[] oldData, byte[] newData)
    {
        ArgumentNullException.ThrowIfNull(oldData);
        ArgumentNullException.ThrowIfNull(newData);

        var control = new List<long>();
        var diff = new List<byte>();
        var extra = new List<byte>();

        if (newData.Length == 0)
        {
            // An empty file needs no bytes and no seek.
        }
        else if (newData.Length > MaxDiffFile || oldData.Length == 0)
        {
            control.Add(0); control.Add(newData.Length); control.Add(0);
            extra.AddRange(newData);
        }
        else
        {
            Build(oldData, newData, control, diff, extra);
        }

        return Pack(control, diff, extra, newData.Length);
    }

    /// <summary>Rebuilds the new file from the old one and its patch.</summary>
    public static byte[] Patch(byte[] oldData, byte[] patch)
    {
        ArgumentNullException.ThrowIfNull(oldData);
        ArgumentNullException.ThrowIfNull(patch);

        if (patch.Length < Magic.Length + 4 + 8)
        {
            throw new InvalidDataException("The patch is shorter than its own header");
        }

        for (var i = 0; i < Magic.Length; i++)
        {
            if (patch[i] != Magic[i]) throw new InvalidDataException("That is not a Matbo patch");
        }

        var version = BitConverter.ToInt32(patch, Magic.Length);
        if (version != Version) throw new InvalidDataException($"Patch version {version} is not one this Hub knows");

        var newSize = BitConverter.ToInt64(patch, Magic.Length + 4);
        if (newSize < 0 || newSize > int.MaxValue) throw new InvalidDataException("The patch names an impossible size");

        using var memory = new MemoryStream(patch, Magic.Length + 4 + 8, patch.Length - Magic.Length - 4 - 8);
        using var inflate = new DeflateStream(memory, CompressionMode.Decompress);
        using var body = new MemoryStream();
        inflate.CopyTo(body);
        var payload = body.GetBuffer();
        var length = (int)body.Length;

        var at = 0;
        var controlCount = ReadInt(payload, ref at, length);
        if (controlCount < 0 || controlCount > length) throw new InvalidDataException("The patch's control list is not readable");

        var controls = new long[controlCount * 3];
        for (var i = 0; i < controls.Length; i++) controls[i] = ReadLong(payload, ref at, length);

        // The diff bytes all come before the extra bytes, so each stream has its own cursor.
        // Reading them as one stream produces a file of the right size and the wrong contents,
        // which is exactly what the hashes on both sides are there to catch.
        var diffAt = at;
        var extraAt = at;
        for (var c = 0; c < controlCount; c++) extraAt += (int)controls[c * 3];

        var result = new byte[newSize];
        var newPos = 0L;
        var oldPos = 0L;

        for (var c = 0; c < controlCount; c++)
        {
            var diffLength = controls[c * 3];
            var extraLength = controls[c * 3 + 1];
            var seekLength = controls[c * 3 + 2];

            // The seek may go backwards: that is how a patch reaches a match that sits earlier in
            // the old file. Only the two copy lengths have to be real lengths.
            if (diffLength < 0 || extraLength < 0) throw new InvalidDataException("The patch has a negative length");
            if (newPos + diffLength > newSize) throw new InvalidDataException("The patch writes past the end of the file");
            if (diffAt + diffLength > length) throw new InvalidDataException("The patch's diff stream ends early");

            for (var i = 0L; i < diffLength; i++)
            {
                var source = oldPos + i;
                var value = source >= 0 && source < oldData.Length ? oldData[source] : 0;
                result[newPos + i] = (byte)(value + payload[diffAt + i]);
            }

            diffAt += (int)diffLength;
            newPos += diffLength;
            oldPos += diffLength;

            if (extraAt + extraLength > length) throw new InvalidDataException("The patch's extra stream ends early");
            if (newPos + extraLength > newSize) throw new InvalidDataException("The patch writes past the end of the file");

            Buffer.BlockCopy(payload, extraAt, result, (int)newPos, (int)extraLength);
            extraAt += (int)extraLength;
            newPos += extraLength;
            oldPos += seekLength;

            if (oldPos < 0 || oldPos > oldData.Length) throw new InvalidDataException("The patch seeks outside the old file");
        }

        if (newPos != newSize) throw new InvalidDataException("The patch did not produce the size it promised");
        return result;
    }

    /// <summary>True when this looks like one of our patches, so a wrong download is caught before it is used.</summary>
    public static bool LooksLikePatch(byte[] patch)
    {
        if (patch.Length < Magic.Length + 4) return false;
        for (var i = 0; i < Magic.Length; i++)
        {
            if (patch[i] != Magic[i]) return false;
        }
        return BitConverter.ToInt32(patch, Magic.Length) == Version;
    }

    // ---- the format ----------------------------------------------------

    private static byte[] Pack(List<long> control, List<byte> diff, List<byte> extra, long newSize)
    {
        using var payload = new MemoryStream();
        WriteInt(payload, control.Count / 3);
        foreach (var value in control) WriteLong(payload, value);
        payload.Write(diff.ToArray());
        payload.Write(extra.ToArray());

        using var output = new MemoryStream();
        output.Write(Magic);
        output.Write(BitConverter.GetBytes(Version));
        output.Write(BitConverter.GetBytes(newSize));
        using (var deflate = new DeflateStream(output, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            payload.Position = 0;
            payload.CopyTo(deflate);
        }
        return output.ToArray();
    }

    private static void WriteInt(Stream stream, int value) => stream.Write(BitConverter.GetBytes(value));
    private static void WriteLong(Stream stream, long value) => stream.Write(BitConverter.GetBytes(value));

    private static int ReadInt(byte[] buffer, ref int at, int length)
    {
        if (at + 4 > length) throw new InvalidDataException("The patch ends inside a number");
        var value = BitConverter.ToInt32(buffer, at);
        at += 4;
        return value;
    }

    private static long ReadLong(byte[] buffer, ref int at, int length)
    {
        if (at + 8 > length) throw new InvalidDataException("The patch ends inside a number");
        var value = BitConverter.ToInt64(buffer, at);
        at += 8;
        return value;
    }

    // ---- bsdiff itself -------------------------------------------------

    private static void Build(byte[] oldData, byte[] newData, List<long> control, List<byte> diff, List<byte> extra)
    {
        var oldSize = oldData.Length;
        var newSize = newData.Length;
        var suffixes = new int[oldSize + 1];
        var ranks = new int[oldSize + 1];

        SuffixSort(suffixes, ranks, oldData, oldSize);

        long scan = 0, length = 0, position = 0, lastScan = 0, lastPosition = 0, lastOffset = 0;

        // The score walk remembers where it got to, so the bytes it already counted for this
        // match are not counted twice as the scan moves forward inside it.
        long scored = 0;

        while (scan < newSize)
        {
            long oldScore = 0;

            for (scan += length, scored = scan; scan < newSize; scan++)
            {
                length = Search(suffixes, oldData, oldSize, newData, newSize, scan, 0, oldSize, out position);

                for (; scored < scan + length; scored++)
                {
                    var source = scored + lastOffset;
                    if (source >= 0 && source < oldSize && oldData[source] == newData[scored]) oldScore++;
                }

                if ((length == oldScore && length != 0) || length > oldScore + 8) break;

                var back = scan + lastOffset;
                if (back >= 0 && back < oldSize && oldData[back] == newData[scan]) oldScore--;
            }

            if (length == oldScore && scan != newSize) continue;

            long scoreForward = 0, lengthForward = 0, s = 0;
            for (long i = 0; lastScan + i < scan && lastPosition + i < oldSize;)
            {
                if (oldData[lastPosition + i] == newData[lastScan + i]) s++;
                i++;
                if (s * 2 - i > scoreForward * 2 - lengthForward)
                {
                    scoreForward = s;
                    lengthForward = i;
                }
            }

            long lengthBackward = 0;
            if (scan < newSize)
            {
                s = 0;
                long scoreBackward = 0;
                for (long i = 1; scan >= lastScan + i && position >= i; i++)
                {
                    if (oldData[position - i] == newData[scan - i]) s++;
                    if (s * 2 - i > scoreBackward * 2 - lengthBackward)
                    {
                        scoreBackward = s;
                        lengthBackward = i;
                    }
                }
            }

            if (lastScan + lengthForward > scan - lengthBackward)
            {
                var overlap = lastScan + lengthForward - (scan - lengthBackward);
                s = 0;
                long scoreSplit = 0, lengthSplit = 0;
                for (long i = 0; i < overlap; i++)
                {
                    if (newData[lastScan + lengthForward - overlap + i] == oldData[lastPosition + lengthForward - overlap + i]) s++;
                    if (newData[scan - lengthBackward + i] == oldData[position - lengthBackward + i]) s--;
                    if (s > scoreSplit)
                    {
                        scoreSplit = s;
                        lengthSplit = i + 1;
                    }
                }
                lengthForward += lengthSplit - overlap;
                lengthBackward -= lengthSplit;
            }

            if (lengthForward < 0) lengthForward = 0;
            if (lengthBackward < 0) lengthBackward = 0;

            var extraLength = (scan - lengthBackward) - (lastScan + lengthForward);
            if (extraLength < 0) extraLength = 0;

            // The order the applier reads: the bytes added from the diff stream, then the bytes
            // copied straight through, then how far to move in the old file.
            control.Add(lengthForward);
            control.Add(extraLength);
            control.Add((position - lengthBackward) - (lastPosition + lengthForward));

            for (var i = 0L; i < lengthForward; i++)
            {
                var source = lastPosition + i;
                var value = source >= 0 && source < oldSize ? oldData[source] : 0;
                diff.Add((byte)(newData[lastScan + i] - value));
            }

            for (var i = 0L; i < extraLength; i++) extra.Add(newData[lastScan + lengthForward + i]);

            lastScan = scan - lengthBackward;
            lastPosition = position - lengthBackward;
            lastOffset = position - scan;
        }
    }

    /// <summary>The longest prefix of newData[newStart..] that appears in oldData, and where.</summary>
    private static long Search(int[] suffixes, byte[] oldData, int oldSize, byte[] newData, int newSize,
        long newStart, long start, long end, out long position)
    {
        while (end - start >= 2)
        {
            var middle = start + (end - start) / 2;
            var compare = Compare(oldData, oldSize, suffixes[middle], newData, newSize, newStart);
            if (compare < 0) start = middle;
            else end = middle;
        }

        var forward = MatchLength(oldData, oldSize, suffixes[start], newData, newSize, newStart);
        var backward = MatchLength(oldData, oldSize, suffixes[end], newData, newSize, newStart);

        if (forward > backward)
        {
            position = suffixes[start];
            return forward;
        }

        position = suffixes[end];
        return backward;
    }

    private static int Compare(byte[] oldData, int oldSize, long oldAt, byte[] newData, int newSize, long newAt)
    {
        var count = (int)Math.Min(oldSize - oldAt, newSize - newAt);
        for (var i = 0; i < count; i++)
        {
            if (oldData[oldAt + i] != newData[newAt + i]) return oldData[oldAt + i] < newData[newAt + i] ? -1 : 1;
        }
        return 0;
    }

    private static long MatchLength(byte[] oldData, int oldSize, long oldAt, byte[] newData, int newSize, long newAt)
    {
        var count = (int)Math.Min(oldSize - oldAt, newSize - newAt);
        var i = 0;
        while (i < count && oldData[oldAt + i] == newData[newAt + i]) i++;
        return i;
    }

    /// <summary>The suffix array, by the sort bsdiff uses: buckets by first byte, then doubling.</summary>
    private static void SuffixSort(int[] suffixes, int[] ranks, byte[] data, int size)
    {
        var buckets = new int[256];
        for (var i = 0; i < size; i++) buckets[data[i]]++;
        for (var i = 1; i < 256; i++) buckets[i] += buckets[i - 1];
        for (var i = 255; i > 0; i--) buckets[i] = buckets[i - 1];
        buckets[0] = 0;

        for (var i = 0; i < size; i++) suffixes[++buckets[data[i]]] = i;
        suffixes[0] = size;
        for (var i = 0; i < size; i++) ranks[i] = buckets[data[i]];
        ranks[size] = 0;
        for (var i = 1; i < 256; i++)
        {
            if (buckets[i] == buckets[i - 1] + 1) suffixes[buckets[i]] = -1;
        }
        suffixes[0] = -1;

        for (var h = 1; suffixes[0] != -(size + 1); h += h)
        {
            var length = 0;
            var i = 0;
            for (; i < size + 1;)
            {
                if (suffixes[i] < 0)
                {
                    length -= suffixes[i];
                    i -= suffixes[i];
                }
                else
                {
                    if (length != 0) suffixes[i - length] = -length;
                    length = ranks[suffixes[i]] + 1 - i;
                    Split(suffixes, ranks, i, length, h, size);
                    i += length;
                    length = 0;
                }
            }
            if (length != 0) suffixes[i - length] = -length;
        }

        for (var i = 0; i < size + 1; i++) suffixes[ranks[i]] = i;
    }

    /// <summary>
    /// The rank of the suffix h bytes along, or the rank of the empty suffix when the suffix is
    /// shorter than that. The empty suffix is the smallest thing in the array, which is what the
    /// sort expects to find at the end of a suffix that runs out.
    /// </summary>
    private static int Rank(int[] ranks, int suffix, int h, int size)
    {
        var index = suffix + h;
        return index >= 0 && index <= size ? ranks[index] : ranks[size];
    }

    private static void Split(int[] suffixes, int[] ranks, int start, int length, int h, int size)
    {
        if (length < 16)
        {
            // The step is the size of the group just sorted, not one: the elements inside a
            // group are already in order and sorting them again would only cost time.
            var j = 1;
            for (var k = start; k < start + length; k += j)
            {
                j = 1;
                var x = Rank(ranks, suffixes[k], h, size);
                for (var i = 1; k + i < start + length; i++)
                {
                    if (Rank(ranks, suffixes[k + i], h, size) < x)
                    {
                        x = Rank(ranks, suffixes[k + i], h, size);
                        j = 0;
                    }
                    if (Rank(ranks, suffixes[k + i], h, size) == x)
                    {
                        var tmp = suffixes[k + j];
                        suffixes[k + j] = suffixes[k + i];
                        suffixes[k + i] = tmp;
                        j++;
                    }
                }
                for (var i = 0; i < j; i++) ranks[suffixes[k + i]] = k + j - 1;
                if (j == 1) suffixes[k] = -1;
            }
            return;
        }

        var pivot = Rank(ranks, suffixes[start + length / 2], h, size);
        int jj = 0, kk = 0;
        for (var i = start; i < start + length; i++)
        {
            if (Rank(ranks, suffixes[i], h, size) < pivot) jj++;
            if (Rank(ranks, suffixes[i], h, size) == pivot) kk++;
        }
        jj += start;
        kk += jj;

        var ii = start;
        var jjj = 0;
        var kkk = 0;
        while (ii < jj)
        {
            if (Rank(ranks, suffixes[ii], h, size) < pivot)
            {
                ii++;
            }
            else if (Rank(ranks, suffixes[ii], h, size) == pivot)
            {
                var tmp = suffixes[ii];
                suffixes[ii] = suffixes[jj + jjj];
                suffixes[jj + jjj] = tmp;
                jjj++;
            }
            else
            {
                var tmp = suffixes[ii];
                suffixes[ii] = suffixes[kk + kkk];
                suffixes[kk + kkk] = tmp;
                kkk++;
            }
        }

        while (jj + jjj < kk)
        {
            if (Rank(ranks, suffixes[jj + jjj], h, size) == pivot)
            {
                jjj++;
            }
            else
            {
                var tmp = suffixes[jj + jjj];
                suffixes[jj + jjj] = suffixes[kk + kkk];
                suffixes[kk + kkk] = tmp;
                kkk++;
            }
        }

        if (jj > start) Split(suffixes, ranks, start, jj - start, h, size);

        for (var i = 0; i < kk - jj; i++) ranks[suffixes[jj + i]] = kk - 1;
        if (jj == kk - 1) suffixes[jj] = -1;

        if (start + length > kk) Split(suffixes, ranks, kk, start + length - kk, h, size);
    }
}

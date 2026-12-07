using System.IO.Compression;
using System.Text;

namespace ProjectArchiver.Core;

/// <summary>gzip in and out, and the read of a gzipped file's first few hundred characters.</summary>
public static class GzipIo
{
    public static bool LooksGzipped(byte[] b) => b.Length > 1 && b[0] == 0x1f && b[1] == 0x8b;

    public static byte[] Decompress(byte[] b)
    {
        using var input = new MemoryStream(b, writable: false);
        using var gz = new GZipStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        gz.CopyTo(output);
        return output.ToArray();
    }

    /// <summary>
    /// The start of a gzipped file, without needing the whole thing: a Premiere project can be
    /// tens of megabytes and only its opening tag says what it is. A stream cut short is not an
    /// error here, it is the normal case, so what came out before the cut is returned.
    /// </summary>
    public static string TextHead(byte[] b, int take)
    {
        using var input = new MemoryStream(b, writable: false);
        using var gz = new GZipStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        var buf = new byte[8192];
        try
        {
            int r;
            while ((r = gz.Read(buf, 0, buf.Length)) > 0)
            {
                output.Write(buf, 0, r);
                if (output.Length >= take) break;
            }
        }
        catch (InvalidDataException) { /* cut short: keep what arrived */ }
        catch (EndOfStreamException) { }

        var all = output.ToArray();
        return Encoding.UTF8.GetString(all, 0, Math.Min(all.Length, take));
    }

    public static byte[] Compress(byte[] b)
    {
        using var output = new MemoryStream();
        using (var gz = new GZipStream(output, CompressionLevel.Optimal, leaveOpen: true))
            gz.Write(b, 0, b.Length);
        return output.ToArray();
    }
}

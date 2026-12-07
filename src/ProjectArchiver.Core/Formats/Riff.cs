using System.Buffers.Binary;
using System.Text;

namespace ProjectArchiver.Core;

/// <summary>One chunk of an After Effects file: a type, and either a list kind with children or a body.</summary>
public sealed class RiffNode
{
    public string Type = "";
    public string Kind = "";
    public byte[]? Data;
    public List<RiffNode>? Kids;
    public bool IsList => Kids != null;
}

/// <summary>
/// The chunk reader and writer for After Effects' RIFX container, ported as it stands. A .aep is
/// chunked, big-endian and padded to even lengths, and the media paths live inside JSON strings in
/// 'alas' chunks, so the writer has to reproduce the exact framing it read or After Effects will
/// refuse the relinked copy.
/// </summary>
public static class Riff
{
    public static List<RiffNode> Parse(byte[] b, int o, int end)
    {
        var items = new List<RiffNode>();
        int limit = Math.Min(end, b.Length);
        while (o + 8 <= limit)
        {
            string type = Encoding.Latin1.GetString(b, o, 4);
            uint size = BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(o + 4));
            long bodyEnd = (long)o + 8 + size;

            if (type == "RIFX" || type == "LIST")
            {
                string kind = o + 12 <= b.Length ? Encoding.Latin1.GetString(b, o + 8, 4) : "";
                int kidsEnd = (int)Math.Min(limit, bodyEnd);
                items.Add(new RiffNode { Type = type, Kind = kind, Kids = Parse(b, o + 12, kidsEnd) });
            }
            else
            {
                int dataEnd = (int)Math.Min(b.Length, bodyEnd);
                int from = Math.Min(o + 8, dataEnd);
                items.Add(new RiffNode { Type = type, Data = b[from..dataEnd] });
            }

            o += 8 + (int)size + ((int)size & 1);
        }
        return items;
    }

    public static byte[] Serialize(IEnumerable<RiffNode> items)
    {
        using var ms = new MemoryStream();
        foreach (var it in items)
        {
            byte[] body = it.Kids != null
                ? Concat(FourCc(it.Kind), Serialize(it.Kids))
                : it.Data ?? Array.Empty<byte>();

            var head = new byte[8];
            FourCc(it.Type).CopyTo(head, 0);
            BinaryPrimitives.WriteUInt32BigEndian(head.AsSpan(4), (uint)body.Length);
            ms.Write(head, 0, 8);
            ms.Write(body, 0, body.Length);
            if ((body.Length & 1) != 0) ms.WriteByte(0);
        }
        return ms.ToArray();
    }

    public static IEnumerable<RiffNode> Walk(IEnumerable<RiffNode> items)
    {
        foreach (var it in items)
        {
            yield return it;
            if (it.Kids != null)
                foreach (var k in Walk(it.Kids))
                    yield return k;
        }
    }

    /// <summary>The children of a list chunk with this kind ('Item', 'Layr', 'Pin ' and so on).</summary>
    public static IEnumerable<RiffNode> Lists(RiffNode it, string kind) =>
        (it.Kids ?? new List<RiffNode>()).Where(k => k.Type == "LIST" && k.Kind == kind);

    private static byte[] FourCc(string s)
    {
        var b = new byte[4];
        var bytes = Encoding.Latin1.GetBytes(s);
        Array.Copy(bytes, b, Math.Min(4, bytes.Length));
        return b;
    }

    private static byte[] Concat(byte[] a, byte[] b)
    {
        var r = new byte[a.Length + b.Length];
        a.CopyTo(r, 0);
        b.CopyTo(r, a.Length);
        return r;
    }
}

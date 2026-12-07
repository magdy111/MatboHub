using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ProjectArchiver.Core;

/// <summary>Media a project points at that the archive cannot follow, and why.</summary>
public sealed record UnsupportedMedia(string Path, string Reason);

/// <summary>What an adapter found in a project file: the media it uses, the media it holds, and how it can be relinked.</summary>
public sealed class ScanFacts
{
    public List<string> Used { get; init; } = new();
    public int Total { get; init; }
    public int Groups { get; init; }
    public List<UnsupportedMedia> Unsupported { get; init; } = new();
    /// <summary>full: the stored paths can be rewritten. text: rewritten as text. manual: read only.</summary>
    public string Relink { get; init; } = "manual";
    /// <summary>True where the file cannot tell used media from unused, so the count of unused is unknown.</summary>
    public bool TotalIsUsed { get; init; }
    public int Unreadable { get; init; }
}

public interface IProjectAdapter
{
    string Label { get; }

    /// <summary>False where the format is read only, so no relinked copy is ever written for it.</summary>
    bool CanRewrite { get; }

    ScanFacts Scan(byte[] bytes);
    /// <summary>Null where the format is never rewritten: DaVinci Resolve, which is read only.</summary>
    byte[]? Rewrite(byte[] bytes, IReadOnlyDictionary<string, string> map);
}

/// <summary>
/// One adapter per editing app. Each knows how to list the media a project uses and, where it is
/// proven, how to rewrite the stored paths. Nothing here writes a project it cannot read back.
/// </summary>
public static class Formats
{
    private static readonly Regex DigitsOnly = new(@"^\d+$", RegexOptions.Compiled);

    /// <summary>JSON that keeps a path's own characters: a path with an accent or Arabic in it must survive a rewrite.</summary>
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false,
    };

    public static readonly IReadOnlyDictionary<string, IProjectAdapter> Adapters =
        new Dictionary<string, IProjectAdapter>(StringComparer.Ordinal)
        {
            ["prproj"] = new PremiereAdapter(),
            ["aep"] = new AfterEffectsAdapter(),
            ["aepx"] = new AfterEffectsXmlAdapter(),
            ["drp"] = new ResolveAdapter(),
        };

    public static bool IsPath(string p) =>
        (p.Contains('\\') || p.Contains('/')) && !DigitsOnly.IsMatch(p);

    public static string EscXml(string s) =>
        s.Replace("&", "&amp;", StringComparison.Ordinal)
         .Replace("<", "&lt;", StringComparison.Ordinal)
         .Replace(">", "&gt;", StringComparison.Ordinal);

    /// <summary>
    /// What kind of project this is, from its content and only from its content. The extension is
    /// used for two cases that cannot be told apart from the bytes (.drp is a zip, .aepx is XML),
    /// and never for the two that can.
    /// </summary>
    public static string? Detect(byte[] bytes, string name)
    {
        string? ext = null;
        var m = Regex.Match(name ?? "", @"\.([^.]+)$");
        if (m.Success) ext = m.Groups[1].Value.ToLowerInvariant();

        if (bytes.Length > 4 &&
            Encoding.Latin1.GetString(bytes, 0, 4) == "RIFX" &&
            bytes.Length >= 12 && Encoding.Latin1.GetString(bytes, 8, 4) == "Egg!")
            return "aep";

        if (bytes.Length >= 2 && bytes[0] == 0x50 && bytes[1] == 0x4b)
            return ext is "drp" or "drt" ? "drp" : null;

        if (GzipIo.LooksGzipped(bytes))
        {
            try
            {
                var head = GzipIo.TextHead(bytes[..Math.Min(bytes.Length, 4_000_000)], 600);
                if (head.Contains("PremiereData", StringComparison.Ordinal)) return "prproj";
            }
            catch { /* not gzip after all */ }
            return null;
        }

        var start = Encoding.UTF8.GetString(bytes, 0, Math.Min(1500, bytes.Length));
        if (start.Contains("<PremiereData", StringComparison.Ordinal)) return "prproj";
        if (Regex.IsMatch(start, "AfterEffectsProject|<AfterEffects") || ext == "aepx") return "aepx";
        return null;
    }

    public static string VersionOf(string kind, byte[] bytes)
    {
        try
        {
            switch (kind)
            {
                case "prproj":
                {
                    bool gz = GzipIo.LooksGzipped(bytes);
                    var head = gz
                        ? GzipIo.TextHead(bytes[..Math.Min(bytes.Length, 4_000_000)], 800)
                        : Encoding.UTF8.GetString(bytes, 0, Math.Min(800, bytes.Length));
                    var m = Regex.Match(head, "<PremiereData[^>]*Version=\"([^\"]+)\"");
                    return m.Success ? "PremiereData " + m.Groups[1].Value : "unknown";
                }
                case "aep":
                {
                    var top = Riff.Parse(bytes, 0, Math.Min(bytes.Length, 4096));
                    var head = top.Count > 0 ? (top[0].Kids ?? new List<RiffNode>()).FirstOrDefault(k => k.Type == "head") : null;
                    if (head?.Data == null) return "unknown";
                    return "head " + Convert.ToHexString(head.Data.AsSpan(0, Math.Min(8, head.Data.Length))).ToLowerInvariant();
                }
                case "aepx":
                {
                    var head = Encoding.UTF8.GetString(bytes, 0, Math.Min(600, bytes.Length));
                    var m = Regex.Match(head, "<AfterEffectsProject[^>]*>");
                    return m.Success ? m.Value[..Math.Min(100, m.Value.Length)] : "unknown";
                }
            }
        }
        catch { /* a version is a nicety: a file that will not give one is still a file */ }
        return "unknown";
    }

    public static string DrpVersion(byte[] bytes)
    {
        try
        {
            var entries = ZipEntries(bytes);
            if (!entries.TryGetValue("project.xml", out var project)) return "unknown";
            var head = Encoding.UTF8.GetString(project, 0, Math.Min(400, project.Length));
            var m = Regex.Match(head, "DbAppVer=\"([^\"]+)\"\\s+DbPrjVer=\"([^\"]+)\"");
            return m.Success ? $"Resolve {m.Groups[1].Value} / project format {m.Groups[2].Value}" : "unknown";
        }
        catch { return "unknown"; }
    }

    internal static Dictionary<string, byte[]> ZipEntries(byte[] bytes)
    {
        var map = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        using var ms = new MemoryStream(bytes, writable: false);
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        foreach (var entry in zip.Entries)
        {
            using var s = entry.Open();
            using var mem = new MemoryStream();
            s.CopyTo(mem);
            map[entry.FullName] = mem.ToArray();
        }
        return map;
    }

    // ---------- Premiere Pro (.prproj) ----------

    private sealed class PremiereAdapter : IProjectAdapter
    {
        public string Label => "Premiere Pro";
        public bool CanRewrite => true;

        public ScanFacts Scan(byte[] bytes)
        {
            bool gz = GzipIo.LooksGzipped(bytes);
            var xml = Encoding.UTF8.GetString(gz ? GzipIo.Decompress(bytes) : bytes);
            var root = MiniXml.Parse(xml);

            var byId = new Dictionary<string, XmlElement>(StringComparer.Ordinal);
            var byUid = new Dictionary<string, XmlElement>(StringComparer.Ordinal);
            var medias = new List<XmlElement>();
            var seqs = new List<XmlElement>();

            foreach (var e in MiniXml.Walk(root))
            {
                var uid = e.Attr("ObjectUID");
                if (uid.Length > 0) byUid[uid] = e;
                var oid = e.Attr("ObjectID");
                if (oid.Length > 0) byId[oid] = e;
                if (e.Name == "Media" && uid.Length > 0) medias.Add(e);
                if (e.Name == "Sequence" && (uid.Length > 0 || oid.Length > 0)) seqs.Add(e);
            }

            // A sequence reaches its media through a chain of object references: the clip, its
            // source, the media source, the media. Everything a sequence can reach is what the
            // archive has to carry; everything else is in the bin but unused, and the app says so
            // rather than copying it.
            var reached = new HashSet<XmlElement>();
            var seen = new HashSet<XmlElement>();
            var stack = new Stack<XmlElement>(seqs);
            while (stack.Count > 0)
            {
                var e = stack.Pop();
                if (!seen.Add(e)) continue;
                if (e.Name == "Media") reached.Add(e);
                foreach (var x in MiniXml.Walk(e))
                {
                    var uref = x.Attr("ObjectURef");
                    if (uref.Length > 0 && byUid.TryGetValue(uref, out var target)) stack.Push(target);
                    var oref = x.Attr("ObjectRef");
                    if (oref.Length > 0 && byId.TryGetValue(oref, out var byIdTarget)) stack.Push(byIdTarget);
                    if (!ReferenceEquals(x, e) && x.Attr("ObjectUID").Length > 0 && x.Name == "Media") reached.Add(x);
                }
            }

            IEnumerable<XmlElement> usedMedias = seqs.Count > 0 ? medias.Where(reached.Contains) : medias;

            var used = new List<string>();
            var usedSet = new HashSet<string>(StringComparer.Ordinal);
            foreach (var m in usedMedias)
            {
                var p = MediaPath(m);
                if (p != null && IsPath(p) && usedSet.Add(p)) used.Add(p);
            }

            var all = new HashSet<string>(StringComparer.Ordinal);
            foreach (var m in medias)
            {
                var p = MediaPath(m);
                if (p != null && IsPath(p)) all.Add(p);
            }

            return new ScanFacts { Used = used, Total = all.Count, Groups = seqs.Count, Relink = "full" };
        }

        public byte[]? Rewrite(byte[] bytes, IReadOnlyDictionary<string, string> map)
        {
            bool gz = GzipIo.LooksGzipped(bytes);
            var xml = Encoding.UTF8.GetString(gz ? GzipIo.Decompress(bytes) : bytes);
            foreach (var kv in map)
            {
                var oldText = EscXml(kv.Key);
                var newText = EscXml(kv.Value);
                xml = xml.Replace(oldText, newText, StringComparison.Ordinal);
                // Premiere writes the same path with either separator; both spellings are replaced.
                if (kv.Key.Contains('\\'))
                    xml = xml.Replace(EscXml(kv.Key.Replace('\\', '/')), newText, StringComparison.Ordinal);
            }
            var rewritten = Encoding.UTF8.GetBytes(xml);
            return gz ? GzipIo.Compress(rewritten) : rewritten;
        }

        private static string? MediaPath(XmlElement m)
        {
            var f = MiniXml.Child(m, "ActualMediaFilePath") ?? MiniXml.Child(m, "FilePath");
            var text = f?.Text.Trim();
            return string.IsNullOrEmpty(text) ? null : text;
        }
    }

    // ---------- After Effects (.aep, RIFX) ----------

    private sealed class AepFoot
    {
        public RiffNode Chunk = null!;
        public JsonObject Json = null!;
        public bool Sequence;
    }

    private sealed class AfterEffectsAdapter : IProjectAdapter
    {
        public string Label => "After Effects";
        public bool CanRewrite => true;

        public ScanFacts Scan(byte[] bytes)
        {
            var top = Riff.Parse(bytes, 0, bytes.Length);
            var (foot, comps, sources) = ReadFootage(top[0].Kids ?? new List<RiffNode>());

            var used = new List<string>();
            var usedSet = new HashSet<string>(StringComparer.Ordinal);
            var all = new HashSet<string>(StringComparer.Ordinal);
            var unsupported = new List<UnsupportedMedia>();

            foreach (var (id, list) in foot)
            {
                foreach (var f in list)
                {
                    var p = Text(f.Json["fullpath"]);
                    if (p == null) continue;
                    if (f.Sequence)
                    {
                        // A sequence is a placeholder After Effects builds from the file's frames.
                        // There is no single file to copy, so it is listed and not followed.
                        if (sources.Contains(id)) unsupported.Add(new UnsupportedMedia(p, "sequence"));
                        continue;
                    }
                    all.Add(p);
                    if (sources.Contains(id) && usedSet.Add(p)) used.Add(p);
                }
            }

            return new ScanFacts
            {
                Used = used,
                Total = all.Count,
                Groups = comps,
                Unsupported = unsupported,
                Relink = "full",
            };
        }

        public byte[]? Rewrite(byte[] bytes, IReadOnlyDictionary<string, string> map)
        {
            var top = Riff.Parse(bytes, 0, bytes.Length);
            var (foot, _, _) = ReadFootage(top[0].Kids ?? new List<RiffNode>());

            foreach (var (_, list) in foot)
            {
                foreach (var f in list)
                {
                    if (f.Sequence) continue;
                    var oldPath = Text(f.Json["fullpath"]);
                    if (oldPath == null || !map.TryGetValue(oldPath, out var newPath)) continue;
                    f.Json["fullpath"] = JsonValue.Create(newPath);
                    f.Chunk.Data = Encoding.UTF8.GetBytes(f.Json.ToJsonString(JsonOptions));
                }
            }

            var body = Riff.Serialize(top[0].Kids ?? new List<RiffNode>());
            var header = new byte[12];
            Encoding.Latin1.GetBytes("RIFX", 0, 4, header, 0);
            BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4), (uint)(body.Length + 4));
            Encoding.Latin1.GetBytes(top[0].Kind.PadRight(4), 0, 4, header, 8);

            uint size = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(4));
            long oldLength = 8 + size + (size & 1);
            if (oldLength > bytes.Length) oldLength = bytes.Length;

            var result = new byte[12 + body.Length + (bytes.Length - oldLength)];
            header.CopyTo(result, 0);
            body.CopyTo(result, 12);
            Array.Copy(bytes, oldLength, result, 12 + body.Length, bytes.Length - oldLength);
            return result;
        }

        private static (List<(uint Id, List<AepFoot>)> Foot, int Comps, HashSet<uint> Sources)
            ReadFootage(List<RiffNode> topKids)
        {
            var items = Riff.Walk(topKids).Where(x => x.Type == "LIST" && x.Kind == "Item").ToList();
            var foot = new List<(uint, List<AepFoot>)>();
            var index = new Dictionary<uint, List<AepFoot>>();
            var comps = new List<RiffNode>();

            foreach (var it in items)
            {
                var idta = (it.Kids ?? new List<RiffNode>()).FirstOrDefault(k => k.Type == "idta");
                if (idta?.Data == null || idta.Data.Length < 0x14) continue;
                int type = BinaryPrimitives.ReadUInt16BigEndian(idta.Data.AsSpan(0));
                uint id = BinaryPrimitives.ReadUInt32BigEndian(idta.Data.AsSpan(0x10));

                if (type == 7)
                {
                    foreach (var pin in Riff.Lists(it, "Pin "))
                    {
                        foreach (var als in Riff.Lists(pin, "Als2"))
                        {
                            var chunk = (als.Kids ?? new List<RiffNode>()).FirstOrDefault(k => k.Type == "alas");
                            if (chunk?.Data == null) continue;
                            JsonObject? json;
                            try { json = JsonNode.Parse(chunk.Data) as JsonObject; }
                            catch { continue; }
                            if (json == null) continue;

                            // A sequence carries one more chunk after its JSON than a plain file
                            // does. That is what tells the two apart, and it is the reason a
                            // sequence is reported instead of silently skipped.
                            int at = pin.Kids!.IndexOf(als);
                            var next = at + 1 < pin.Kids.Count ? pin.Kids[at + 1] : null;
                            bool extra = next != null &&
                                         (next.Type == "Utf8" || (next.Type == "LIST" && next.Kind == "StVc"));

                            if (!index.TryGetValue(id, out var list))
                            {
                                list = new List<AepFoot>();
                                index[id] = list;
                                foot.Add((id, list));
                            }
                            list.Add(new AepFoot
                            {
                                Chunk = chunk,
                                Json = json,
                                Sequence = Truthy(json["target_is_folder"]) || extra,
                            });
                        }
                    }
                }
                else if (type == 4) comps.Add(it);
            }

            var sources = new HashSet<uint>();
            foreach (var c in comps)
            {
                foreach (var l in Riff.Lists(c, "Layr"))
                {
                    var ldta = (l.Kids ?? new List<RiffNode>()).FirstOrDefault(k => k.Type == "ldta");
                    if (ldta?.Data != null && ldta.Data.Length >= 0x2c)
                        sources.Add(BinaryPrimitives.ReadUInt32BigEndian(ldta.Data.AsSpan(0x28)));
                }
            }

            return (foot, comps.Count, sources);
        }

        private static bool Truthy(JsonNode? node)
        {
            if (node == null) return false;
            if (node is JsonValue v)
            {
                if (v.TryGetValue<bool>(out var b)) return b;
                if (v.TryGetValue<double>(out var d)) return d != 0;
                if (v.TryGetValue<string>(out var s)) return s.Length > 0;
            }
            return true;
        }

        private static string? Text(JsonNode? node)
        {
            if (node is JsonValue v && v.TryGetValue<string>(out var s)) return s;
            return null;
        }
    }

    // ---------- After Effects XML (.aepx): the paths are text ----------

    private sealed class AfterEffectsXmlAdapter : IProjectAdapter
    {
        private static readonly Regex JsonPath =
            new("\"fullpath\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"", RegexOptions.Compiled);
        private static readonly Regex AttrPath = new("fullpath=\"([^\"]*)\"", RegexOptions.Compiled);

        public string Label => "After Effects (XML)";
        public bool CanRewrite => true;

        public ScanFacts Scan(byte[] bytes)
        {
            var text = Encoding.UTF8.GetString(bytes);
            var found = new List<string>();
            var set = new HashSet<string>(StringComparer.Ordinal);

            foreach (Match m in JsonPath.Matches(text))
            {
                try
                {
                    var v = JsonSerializer.Deserialize<string>("\"" + m.Groups[1].Value + "\"");
                    if (v != null && set.Add(v)) found.Add(v);
                }
                catch { /* a path that will not unescape is not a path */ }
            }
            foreach (Match m in AttrPath.Matches(text))
            {
                var v = m.Groups[1].Value.Replace("&amp;", "&", StringComparison.Ordinal);
                if (set.Add(v)) found.Add(v);
            }

            var used = found.Where(IsPath).ToList();
            return new ScanFacts { Used = used, Total = used.Count, Groups = 0, Relink = "text", TotalIsUsed = true };
        }

        public byte[]? Rewrite(byte[] bytes, IReadOnlyDictionary<string, string> map)
        {
            var text = Encoding.UTF8.GetString(bytes);
            foreach (var kv in map)
            {
                var from = Variants(kv.Key);
                var to = Variants(kv.Value);
                for (int i = 0; i < from.Count && i < to.Count; i++)
                    text = text.Replace(from[i], to[i], StringComparison.Ordinal);
            }
            return Encoding.UTF8.GetBytes(text);
        }

        /// <summary>The spellings a path can take in this format: plain, with doubled separators, XML-escaped.</summary>
        private static List<string> Variants(string p)
        {
            var list = new List<string>();
            void Add(string s) { if (!list.Contains(s, StringComparer.Ordinal)) list.Add(s); }
            Add(p);
            Add(p.Replace("\\", "\\\\", StringComparison.Ordinal));
            Add(EscXml(p));
            Add(EscXml(p.Replace("\\", "\\\\", StringComparison.Ordinal)));
            return list;
        }
    }

    // ---------- DaVinci Resolve (.drp). Read only: the project is never rewritten. ----------

    private sealed class ResolveAdapter : IProjectAdapter
    {
        private static readonly Regex MediaFilePath = new("<MediaFilePath>([^<]*)</MediaFilePath>", RegexOptions.Compiled);
        private static readonly Regex ClipBlob = new("<Clip>([0-9a-f]{20,})</Clip>", RegexOptions.Compiled);

        public string Label => "DaVinci Resolve";
        public bool CanRewrite => false;

        public ScanFacts Scan(byte[] bytes)
        {
            var entries = ZipEntries(bytes);
            var timeline = new List<string>();
            var timelineSet = new HashSet<string>(StringComparer.Ordinal);
            var pool = new HashSet<string>(StringComparer.Ordinal);
            int unreadable = 0, seqs = 0;

            foreach (var (name, buf) in entries)
            {
                if (!name.EndsWith(".xml", StringComparison.Ordinal)) continue;
                var text = Encoding.UTF8.GetString(buf);

                if (name.StartsWith("SeqContainer/", StringComparison.Ordinal))
                {
                    seqs++;
                    foreach (Match m in MediaFilePath.Matches(text))
                    {
                        var p = m.Groups[1].Value.Replace("&amp;", "&", StringComparison.Ordinal);
                        if (IsPath(p) && timelineSet.Add(p)) timeline.Add(p);
                    }
                }

                if (name.StartsWith("MediaPool/", StringComparison.Ordinal))
                {
                    foreach (Match m in ClipBlob.Matches(text))
                    {
                        var (path, skip) = ClipPath(m.Groups[1].Value);
                        if (path != null && IsPath(path)) pool.Add(path);
                        else if (skip != null) unreadable++;
                    }
                }
            }

            var all = new HashSet<string>(timeline, StringComparer.Ordinal);
            all.UnionWith(pool);

            return new ScanFacts
            {
                Used = timeline,
                Total = all.Count,
                Groups = seqs,
                Relink = "manual",
                Unreadable = unreadable,
            };
        }

        public byte[]? Rewrite(byte[] bytes, IReadOnlyDictionary<string, string> map) => null;

        /// <summary>
        /// A Resolve media-pool clip is a protobuf message in hex: field 1 the folder, field 2 the
        /// file name. Two compressions are seen in the wild, one of which this build cannot open;
        /// those clips are counted as unreadable and said so, which is what the old build does too.
        /// </summary>
        private static (string? Path, string? Skip) ClipPath(string hex)
        {
            byte[] b;
            try { b = Convert.FromHexString(hex); }
            catch { return (null, "format"); }

            if (b.Length < 10 || BinaryPrimitives.ReadUInt32BigEndian(b) != 2) return (null, "format");
            byte flag = b[8];
            ReadOnlySpan<byte> body = b.AsSpan(9);

            if (flag == 0x81) return (null, "zstd");
            if (flag != 0x80) return (null, "format");

            int o = 0;
            string? dir = null, file = null;
            try
            {
                while (o < body.Length)
                {
                    var (tag, afterTag) = Varint(body, o);
                    o = afterTag;
                    int field = (int)(tag >> 3);
                    int wire = (int)(tag & 7);

                    if (wire == 2)
                    {
                        var (len, afterLen) = Varint(body, o);
                        o = afterLen;
                        if (len < 0 || o + len > body.Length) return (null, "format");
                        var value = Encoding.UTF8.GetString(body.Slice(o, (int)len));
                        o += (int)len;
                        if (field == 1 && dir == null) dir = value;
                        else if (field == 2 && file == null) file = value;
                        if (dir != null && file != null) break;
                    }
                    else if (wire == 0) { o = Varint(body, o).Position; }
                    else if (wire == 1) o += 8;
                    else if (wire == 5) o += 4;
                    else break;
                }
            }
            catch { return (null, "format"); }

            if (dir == null || file == null) return (null, "format");
            var folder = dir.TrimEnd('\\', '/');
            var separator = dir.Contains('\\') ? "\\" : "/";
            return (folder + separator + file, null);
        }

        private static (long Value, int Position) Varint(ReadOnlySpan<byte> b, int o)
        {
            long value = 0;
            int shift = 0;
            while (true)
            {
                byte x = b[o++];
                value += (long)(x & 0x7f) << shift;
                if ((x & 0x80) == 0) break;
                shift += 7;
            }
            return (value, o);
        }
    }
}

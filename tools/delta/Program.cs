using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using MatboHub.Services;

// Builds the patch update for one release: the manifest that says what every file must become,
// and a binary patch for each file that changed. It prints one JSON line so the workflow can
// decide whether the patch is small enough to publish, and it never writes anything the Hub
// could not verify, because every entry carries the hash on both sides.

var options = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
for (var i = 0; i < args.Length - 1; i += 2)
{
    if (args[i].StartsWith("--")) options[args[i][2..]] = args[i + 1];
}

string Need(string name) =>
    options.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value)
        ? value
        : throw new ArgumentException($"--{name} is required");

var oldZip = Need("old");
var newZip = Need("new");
var id = Need("id");
var from = Need("from");
var version = Need("version");
var output = Need("out");

static Dictionary<string, byte[]> Read(string zip)
{
    var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
    using var archive = ZipFile.OpenRead(zip);
    foreach (var entry in archive.Entries)
    {
        if (entry.FullName.EndsWith("/", StringComparison.Ordinal)) continue;
        using var stream = entry.Open();
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        files[entry.FullName.Replace('\\', '/')] = buffer.ToArray();
    }
    return files;
}

static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

var before = Read(oldZip);
var after = Read(newZip);

var manifest = new Manifest
{
    Format = 1,
    Id = id,
    Version = version,
    From = from
};

var patches = new List<(string Name, byte[] Bytes)>();
var changed = 0;
var patchBytes = 0L;

foreach (var (path, bytes) in after.OrderBy(p => p.Key, StringComparer.Ordinal))
{
    var file = new FileEntry { Path = path, Size = bytes.Length, Sha256 = Hash(bytes) };

    before.TryGetValue(path, out var previous);
    if (previous is null)
    {
        // A new file: patched against nothing, which stores it whole inside the patch.
        file.Patch = $"p/{patches.Count:D4}.bin";
        var patch = BSDiff.Diff(Array.Empty<byte>(), bytes);
        patches.Add((file.Patch, patch));
        patchBytes += patch.Length;
        changed++;
    }
    else if (!previous.AsSpan().SequenceEqual(bytes))
    {
        file.OldSha256 = Hash(previous);
        file.Patch = $"p/{patches.Count:D4}.bin";
        var patch = BSDiff.Diff(previous, bytes);
        patches.Add((file.Patch, patch));
        patchBytes += patch.Length;
        changed++;
    }

    manifest.Files.Add(file);
}

manifest.Removed.AddRange(before.Keys.Where(k => !after.ContainsKey(k)).OrderBy(k => k, StringComparer.Ordinal));

Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
if (File.Exists(output)) File.Delete(output);

using (var archive = ZipFile.Open(output, ZipArchiveMode.Create))
{
    var entry = archive.CreateEntry("manifest.json", CompressionLevel.SmallestSize);
    using (var stream = entry.Open())
    {
        JsonSerializer.Serialize(stream, manifest, new JsonSerializerOptions
        {
            WriteIndented = false,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        });
    }

    foreach (var (name, bytes) in patches)
    {
        var patchEntry = archive.CreateEntry(name, CompressionLevel.SmallestSize);
        using var stream = patchEntry.Open();
        stream.Write(bytes);
    }
}

var deltaSize = new FileInfo(output).Length;
var fullSize = new FileInfo(newZip).Length;
var ratio = fullSize == 0 ? 1 : (double)deltaSize / fullSize;

Console.WriteLine(JsonSerializer.Serialize(new
{
    full = fullSize,
    delta = deltaSize,
    ratio,
    files = after.Count,
    changed,
    added = after.Keys.Count(k => !before.ContainsKey(k)),
    removed = manifest.Removed.Count,
    patchBytes
}));

sealed class Manifest
{
    [JsonPropertyName("format")] public int Format { get; set; }
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("version")] public string Version { get; set; } = "";
    [JsonPropertyName("from")] public string From { get; set; } = "";
    [JsonPropertyName("files")] public List<FileEntry> Files { get; set; } = new();
    [JsonPropertyName("removed")] public List<string> Removed { get; set; } = new();
}

sealed class FileEntry
{
    [JsonPropertyName("path")] public string Path { get; set; } = "";
    [JsonPropertyName("size")] public long Size { get; set; }
    [JsonPropertyName("sha256")] public string Sha256 { get; set; } = "";
    [JsonPropertyName("oldSha256")] public string? OldSha256 { get; set; }
    [JsonPropertyName("patch")] public string? Patch { get; set; }
}

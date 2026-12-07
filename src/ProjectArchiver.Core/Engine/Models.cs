using System.Text.Json.Serialization;

namespace ProjectArchiver.Core;

/// <summary>What a run is doing at this moment, in the words the log and a report use.</summary>
public sealed class RunTrace
{
    public string? Stage { get; set; }
    public string? Op { get; set; }
    public string? Kind { get; set; }
    public string? App { get; set; }
    public string? Version { get; set; }
    public string? Rewrite { get; set; }
    public string? Compress { get; set; }
    public string? Verify { get; set; }
    public string? Mode { get; set; }
    public string? Policy { get; set; }
    public int? Used { get; set; }
    public int? Missing { get; set; }
    public int? NotUsed { get; set; }
    public int? Unsupported { get; set; }
    public int? Unreadable { get; set; }
    public int? Copied { get; set; }
    public long? Bytes { get; set; }

    public void SetCounts(ScanResult s)
    {
        Used = s.Used; Missing = s.Missing; NotUsed = s.NotUsed;
        Unsupported = s.Unsupported.Count; Unreadable = s.Unreadable; Bytes = s.Bytes;
    }
}

public sealed class ScannedFile
{
    public required string Path { get; init; }
    public required string Name { get; init; }
    public long Size { get; init; }
    public bool Missing { get; init; }
}

public sealed class ScanResult
{
    public required string Project { get; init; }
    public required string Kind { get; init; }
    public required string App { get; init; }
    public required string Relink { get; init; }
    public int Groups { get; init; }
    public int Used { get; init; }
    public int NotUsed { get; init; }
    public bool NotUsedKnown { get; init; }
    public List<UnsupportedMedia> Unsupported { get; init; } = new();
    public int Unreadable { get; init; }
    public int Missing { get; init; }
    public long Bytes { get; init; }
    public List<ScannedFile> Files { get; init; } = new();
    public int EstimateSeconds { get; init; }
}

public sealed class ProgressEvent
{
    public required string Phase { get; init; }
    public int Index { get; init; }
    public int Total { get; init; }
    public string? Name { get; init; }
    public long Bytes { get; init; }
    public long TotalBytes { get; init; }
    public bool Skipped { get; init; }
}

public sealed class VerifyResult
{
    public bool Ok { get; init; }
    public List<string> Bad { get; init; } = new();
    public int Checked { get; init; }
}

public sealed class ArchiveResult
{
    public required string Zip { get; init; }
    public int Level { get; init; }
    public required string Kind { get; init; }
    public required string App { get; init; }
    public int Files { get; init; }
    public List<string> Missing { get; init; } = new();
    public List<string> NotFollowed { get; init; } = new();
    public long Bytes { get; init; }
    public VerifyResult? Verified { get; init; }
}

public sealed class RestoreResult
{
    /// <summary>done, or conflicts when nothing was written because something was already there.</summary>
    public required string Status { get; init; }
    public string? Kind { get; init; }
    public string? App { get; init; }
    public string? Relink { get; init; }
    public string? Project { get; init; }
    public string? Original { get; init; }
    public string? MediaFolder { get; init; }
    public int Written { get; init; }
    public int Skipped { get; init; }
    public List<string> Missing { get; init; } = new();
    public List<string> NotFollowed { get; init; } = new();
    public List<string> Conflicts { get; init; } = new();
}

/// <summary>Everything a restore needs to know about an archive, written beside the media inside it.</summary>
public sealed class Manifest
{
    [JsonPropertyName("format")] public int Format { get; set; } = 2;
    [JsonPropertyName("kind")] public string Kind { get; set; } = "";
    [JsonPropertyName("app")] public string App { get; set; } = "";
    [JsonPropertyName("relink")] public string Relink { get; set; } = "manual";
    [JsonPropertyName("project")] public string Project { get; set; } = "";
    [JsonPropertyName("created")] public string Created { get; set; } = "";
    [JsonPropertyName("compression")] public int Compression { get; set; }
    [JsonPropertyName("media")] public List<ManifestMedia> Media { get; set; } = new();
    [JsonPropertyName("missing")] public List<string> Missing { get; set; } = new();
    [JsonPropertyName("notFollowed")] public List<string> NotFollowed { get; set; } = new();
    [JsonPropertyName("projectSha256")] public string ProjectSha256 { get; set; } = "";
}

public sealed class ManifestMedia
{
    [JsonPropertyName("original")] public string Original { get; set; } = "";
    [JsonPropertyName("entry")] public string Entry { get; set; } = "";
    [JsonPropertyName("size")] public long Size { get; set; }
    [JsonPropertyName("sha256")] public string Sha256 { get; set; } = "";
}

/// <summary>What went wrong, in a form the interface can act on: a code, and what the code needs to explain itself.</summary>
public sealed class ArchiveException : Exception
{
    public string Code { get; }
    public long? Need { get; }
    public long? Free { get; }
    public string? Entry { get; }

    public ArchiveException(string code, string message, long? need = null, long? free = null, string? entry = null)
        : base(message)
    {
        Code = code;
        Need = need;
        Free = free;
        Entry = entry;
    }
}

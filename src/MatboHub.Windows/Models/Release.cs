using System;
using System.Collections.Generic;
using System.Linq;

namespace MatboHub.Models;

public sealed class ReleaseAsset
{
    public string Name { get; init; } = "";
    public string DownloadUrl { get; init; } = "";
    public string? Digest { get; init; }
    public long Size { get; init; }
}

public sealed class ReleaseInfo
{
    public string Version { get; init; } = "";
    public string Tag { get; init; } = "";
    public string Notes { get; init; } = "";

    /// <summary>The changelog in Arabic, when the catalog carries one.</summary>
    public string NotesAr { get; init; } = "";

    /// <summary>Image URLs published with the release, in the order they should be shown.</summary>
    public List<string> Screenshots { get; init; } = new();

    /// <summary>The icon published with the release, used before the app is installed.</summary>
    public string IconUrl { get; init; } = "";

    /// <summary>The card art for this app, a picture kept in the repository rather than an asset
    /// on a release, so the card never depends on a release that may be cleaned up later.</summary>
    public string CardUrl { get; init; } = "";

    /// <summary>The same art composed for the wide hero, when the repository carries one.</summary>
    public string HeroCardUrl { get; init; } = "";
    public DateTimeOffset? PublishedAt { get; init; }
    public bool Prerelease { get; init; }
    public List<ReleaseAsset> Assets { get; init; } = new();

    public ReleaseAsset? AppAsset(string id)
    {
        var zips = Assets.Where(a => a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)).ToList();
        if (zips.Count == 0) return null;

        var named = zips.FirstOrDefault(a => a.Name.StartsWith(id, StringComparison.OrdinalIgnoreCase));
        if (named is not null) return named;

        // One zip in the release is unambiguous. Several means the release carries builds
        // for more than one app, and taking the first would install the wrong app under
        // this one's name, so report no build instead.
        return zips.Count == 1 ? zips[0] : null;
    }

    public ReleaseAsset? ChecksumAsset() =>
        Assets.FirstOrDefault(a =>
            a.Name.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase) ||
            a.Name.EndsWith(".sha256", StringComparison.OrdinalIgnoreCase));
}

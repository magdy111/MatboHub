using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace MatboHub.Models;

public sealed class Catalog
{
    public List<CatalogApp> Apps { get; set; } = new();
}

public sealed class CatalogApp
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";

    /// <summary>The same line in Arabic. Empty means the English one is shown.</summary>
    public string DescriptionAr { get; set; } = "";

    /// <summary>The app in one sentence in Arabic, for its own page.</summary>
    public string DescriptionLongAr { get; set; } = "";

    /// <summary>True for an app that is still in beta: it wears a tag beside its name.</summary>
    public bool Beta { get; set; }

    public string Version { get; set; } = "";
    public string Channel { get; set; } = "stable";
    public string Url { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public string Notes { get; set; } = "";

    /// <summary>The changelog in Arabic. Empty means the English one is shown.</summary>
    public string NotesAr { get; set; } = "";

    /// <summary>Image URLs published with the release, in the order they should be shown.</summary>
    public List<string> Screenshots { get; set; } = new();

    /// <summary>The icon published with the release, used before the app is installed.</summary>
    [JsonPropertyName("icon")]
    public string IconUrl { get; set; } = "";

    /// <summary>The app's card art, committed in the repository. Never a release asset: a release
    /// can be cleaned up, and the picture on a card must not go with it.</summary>
    [JsonPropertyName("card")]
    public string CardUrl { get; set; } = "";

    /// <summary>The same art composed for the wide hero.</summary>
    [JsonPropertyName("heroCard")]
    public string HeroCardUrl { get; set; } = "";
    public string MinWindows { get; set; } = "";

    // The app's own words. They live in the catalog so an app can be added without a Hub
    // build: without them a new entry would arrive with no name and an empty page.
    public string Category { get; set; } = "";
    public string CategoryAr { get; set; } = "";
    public string Glyph { get; set; } = "";
    public List<string> Features { get; set; } = new();
    public List<string> FeaturesAr { get; set; } = new();
    public string DataFolder { get; set; } = "";

    /// <summary>The repository its releases come from. Empty means this one.</summary>
    public string Repo { get; set; } = "";

    /// <summary>
    /// The patch update for this version, when one was published: the small file that turns the
    /// previous version into this one. Absent means every machine downloads the full package,
    /// which is exactly what happened before deltas existed.
    /// </summary>
    public CatalogDelta? Delta { get; set; }
}

/// <summary>The patch update published beside a full package.</summary>
public sealed class CatalogDelta
{
    /// <summary>The version the patch starts from. Only a machine on exactly this version uses it.</summary>
    public string From { get; set; } = "";

    /// <summary>The file name on the release.</summary>
    public string Asset { get; set; } = "";

    public long Size { get; set; }
    public string Sha256 { get; set; } = "";
}

public sealed class InstalledApp
{
    public string Version { get; set; } = "";
    public string Path { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public string PreviousVersion { get; set; } = "";
    public DateTimeOffset? InstalledAt { get; set; }
}

public sealed class AppRow
{
    public string Id { get; set; } = "";
    public bool HasRepo { get; set; } = true;
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";

    /// <summary>
    /// The app in one full sentence, for its own page. The card wears <see cref="Description"/>,
    /// which has to fit on one line beside the action.
    /// </summary>
    public string DescriptionLong { get; set; } = "";

    /// <summary>The same two lines in Arabic, when the app has them.</summary>
    public string DescriptionAr { get; set; } = "";
    public string DescriptionLongAr { get; set; } = "";
    public bool Beta { get; set; }

    public string InstalledVersion { get; set; } = "";
    public string AvailableVersion { get; set; } = "";
    public string Status { get; set; } = "";
    public bool HasUpdate { get; set; }

    /// <summary>
    /// True only when a release the Hub actually read carries a Windows build for this app.
    /// A registry entry with no published release stays false, and a row that cannot be
    /// installed never gets an Install or Update button and never shows a version.
    /// </summary>
    public bool CanInstall { get; set; }

    /// <summary>Bytes of the Windows build on offer, 0 when the release does not say.</summary>
    public long Size { get; set; }

    /// <summary>True when this row came from the saved catalog rather than the network.</summary>
    public bool FromCache { get; set; }

    /// <summary>
    /// The tag of the release this row describes. Every app lives in one repository, so
    /// /releases/latest would open whichever app published last; the tag names this app's own.
    /// </summary>
    public string ReleaseTag { get; set; } = "";

    /// <summary>What the release says changed, shown before an update is taken.</summary>
    public string Notes { get; set; } = "";

    /// <summary>The same text in Arabic, when the catalog carries it.</summary>
    public string NotesAr { get; set; } = "";

    /// <summary>Image URLs published with the release, in the order they should be shown.</summary>
    public List<string> Screenshots { get; set; } = new();

    /// <summary>The icon published with the release, used before the app is installed.</summary>
    public string IconUrl { get; set; } = "";

    /// <summary>The card art for this app, from the repository. Empty means the drawn card.</summary>
    public string CardUrl { get; set; } = "";

    /// <summary>The wide hero art for this app. Empty means the drawn hero.</summary>
    public string HeroCardUrl { get; set; } = "";
}

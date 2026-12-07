using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using MatboHub.Models;

namespace MatboHub.Services;

public sealed class ReleasesResult
{
    public ReleaseInfo? Release { get; init; }
    public string Message { get; init; } = "";
    public bool NotFound { get; init; }
    public bool RateLimited { get; init; }
    public bool NoRelease { get; init; }
    public bool FromCache { get; init; }
    public bool Ok => Release is not null;
}

/// <summary>
/// Finds the newest release of a repository without touching api.github.com.
///
/// The API allows 60 requests an hour per IP address, shared by everyone behind that
/// address, and the Hub spent it fast enough that a normal person saw a rate-limit
/// message minutes after installing. So the sources here are, in order:
///
///   1. catalog.json, committed to the repository by the release workflow: exact version,
///      asset name, size and SHA-256 for every app, in one request.
///   2. the releases feed (releases.atom) for the newest tag and its notes, plus
///      SHA256SUMS.txt from the release for the asset name and the checksum.
///   3. the last catalog we managed to read, kept on disk.
///
/// If all three fail the caller gets a "could not check" answer and shows the person a
/// plain sentence plus a link to the release page. No route here uses an API budget.
/// </summary>
public static class ReleasesClient
{
    private const string UserAgent = "MatboHub-Windows/0.1.19.1";

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    // repo -> (etag, body). Kept for the session so a repeat check costs a 304, not a body.
    private static readonly Dictionary<string, (string Etag, string Body)> Cache =
        new(StringComparer.OrdinalIgnoreCase);

    public static string CatalogUrl(string repo) => $"https://raw.githubusercontent.com/{repo}/main/catalog.json";

    public static string AtomUrl(string repo) => $"https://github.com/{repo}/releases.atom";

    public static string AssetUrl(string repo, string tag, string asset) =>
        $"https://github.com/{repo}/releases/download/{tag}/{asset}";

    public static string ChecksumUrl(string repo, string tag) => AssetUrl(repo, tag, "SHA256SUMS.txt");

    private static string CacheFolder => Path.Combine(Log.DataDirectory, "catalog-cache");

    private static string CacheFile(string repo) =>
        Path.Combine(CacheFolder, repo.Replace('/', '_') + ".json");

    public static async Task<ReleasesResult> GetLatestAsync(RegistryEntry entry, string channel, CancellationToken token)
    {
        var all = await GetLatestManyAsync(new[] { entry }, channel, token);
        return all.TryGetValue(entry.Id, out var one)
            ? one
            : new ReleasesResult { Message = Localization.T("updates.couldnot") };
    }

    /// <summary>
    /// One read per repository per check, shared by every app that lives in it.
    /// </summary>
    public static async Task<Dictionary<string, ReleasesResult>> GetLatestManyAsync(
        IReadOnlyList<RegistryEntry> entries,
        string channel,
        CancellationToken token)
    {
        var results = new Dictionary<string, ReleasesResult>(StringComparer.OrdinalIgnoreCase);
        var withRepo = entries.Where(e => e.HasRepo).ToList();

        foreach (var group in withRepo.GroupBy(e => e.Repo, StringComparer.OrdinalIgnoreCase))
        {
            var apps = group.ToList();
            Dictionary<string, ReleasesResult> answers;
            try
            {
                answers = await ReadRepoAsync(group.Key, apps, channel, token);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                Log.Warn($"Updates: {group.Key} could not be read: {ex.GetType().Name}: {ex.Message}");
                answers = ForAll(apps, new ReleasesResult { Message = Localization.T("updates.couldnot") });
            }

            foreach (var pair in answers)
            {
                results[pair.Key] = pair.Value;
            }
        }

        return results;
    }

    private static async Task<Dictionary<string, ReleasesResult>> ReadRepoAsync(
        string repo,
        List<RegistryEntry> apps,
        string channel,
        CancellationToken token)
    {
        var wantsBeta = string.Equals(channel, "beta", StringComparison.OrdinalIgnoreCase);

        var catalog = await ReadCatalogAsync(repo, token);
        if (catalog is not null)
        {
            var answers = FromCatalog(repo, apps, catalog, wantsBeta, fromCache: false);
            SaveCache(repo, catalog);
            return answers;
        }

        var feed = await ReadFeedAsync(repo, apps, wantsBeta, token);
        if (feed is not null)
        {
            return feed;
        }

        var cached = LoadCache(repo);
        if (cached is not null)
        {
            Log.Warn($"Updates: {repo} is answering from the cached catalog");
            return FromCatalog(repo, apps, cached, wantsBeta, fromCache: true);
        }

        return ForAll(apps, new ReleasesResult { Message = Localization.T("updates.couldnot") });
    }

    // ---- 1. the catalog file -----------------------------------------------------------

    private static async Task<CatalogFile?> ReadCatalogAsync(string repo, CancellationToken token)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, CatalogUrl(repo));
            request.Headers.UserAgent.ParseAdd(UserAgent);
            if (Cache.TryGetValue(repo, out var cached) && !string.IsNullOrEmpty(cached.Etag))
            {
                request.Headers.TryAddWithoutValidation("If-None-Match", cached.Etag);
            }

            using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseContentRead, token);

            if (response.StatusCode == HttpStatusCode.NotModified && Cache.TryGetValue(repo, out var hit))
            {
                Log.Info($"Updates: catalog for {repo} unchanged (304)");
                return ParseCatalog(hit.Body, repo);
            }

            if (!response.IsSuccessStatusCode)
            {
                Log.Warn($"Updates: catalog for {repo} returned {(int)response.StatusCode}");
                return null;
            }

            var body = await response.Content.ReadAsStringAsync(token);
            var etag = response.Headers.ETag?.Tag ?? "";
            Cache[repo] = (etag, body);
            return ParseCatalog(body, repo);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.Warn($"Updates: catalog for {repo} could not be fetched: {ex.Message}");
            return null;
        }
    }

    private static CatalogFile? ParseCatalog(string json, string repo)
    {
        try
        {
            // The file may arrive with a byte-order mark depending on who wrote it.
            var catalog = JsonSerializer.Deserialize<CatalogFile>(json.TrimStart('\uFEFF'), JsonOptions);
            if (catalog is null || catalog.Apps.Count == 0)
            {
                Log.Warn($"Updates: catalog for {repo} has no apps in it");
                return null;
            }

            return catalog;
        }
        catch (Exception ex)
        {
            Log.Warn($"Updates: catalog for {repo} could not be read: {ex.Message}");
            return null;
        }
    }

    private static Dictionary<string, ReleasesResult> FromCatalog(
        string repo,
        List<RegistryEntry> apps,
        CatalogFile catalog,
        bool wantsBeta,
        bool fromCache)
    {
        var results = new Dictionary<string, ReleasesResult>(StringComparer.OrdinalIgnoreCase);

        foreach (var app in apps)
        {
            var entry = catalog.Apps.FirstOrDefault(a =>
                string.Equals(a.Id, app.Id, StringComparison.OrdinalIgnoreCase));

            if (entry is null)
            {
                results[app.Id] = new ReleasesResult { NoRelease = true, Message = Localization.T("updates.norelease") };
                continue;
            }

            // Each platform reads its own release out of the entry. A release that only carries
            // another platform's package is not a release for this one.
            var mine = entry.Downloads is not null
                       && entry.Downloads.TryGetValue(BuildInfo.Platform, out var platformDownload)
                ? platformDownload
                : null;

            var version = !string.IsNullOrEmpty(mine?.Version) ? mine!.Version : entry.Version;
            if (string.IsNullOrEmpty(version))
            {
                results[app.Id] = new ReleasesResult { NoRelease = true, Message = Localization.T("updates.norelease") };
                continue;
            }

            if (mine is null
                && entry.Platforms is { Count: > 0 } declared
                && !declared.Contains(BuildInfo.Platform, StringComparer.OrdinalIgnoreCase))
            {
                results[app.Id] = new ReleasesResult { NoRelease = true, Message = Localization.T("updates.norelease") };
                continue;
            }

            if (entry.Prerelease && !wantsBeta)
            {
                results[app.Id] = new ReleasesResult { NoRelease = true, Message = Localization.T("updates.betaonly") };
                continue;
            }

            var tag = !string.IsNullOrEmpty(mine?.Tag) ? mine!.Tag
                : string.IsNullOrEmpty(entry.Tag) ? $"{app.Id}-v{version}" : entry.Tag;
            var asset = !string.IsNullOrEmpty(mine?.Asset) ? mine!.Asset
                : string.IsNullOrEmpty(entry.Asset) ? $"{app.Id}-win-x64-{version}.zip" : entry.Asset;
            var pick = PickDownload(entry, BuildInfo.Platform, BuildInfo.IsPublic);
            if (!string.IsNullOrEmpty(pick.Asset)) asset = pick.Asset;

            // A package that is not this platform's is never offered, whatever the catalog says:
            // the two platforms share a release, and the wrong file here would be installed.
            if (!IsWindowsPackage(asset))
            {
                Log.Warn($"Updates: {app.Id} {version} names {asset}, which is not a Windows package");
                results[app.Id] = new ReleasesResult { NoRelease = true, Message = Localization.T("updates.norelease") };
                continue;
            }
            var assetSize = pick.Size;
            var assetSha = pick.Sha256;

            results[app.Id] = new ReleasesResult
            {
                FromCache = fromCache,
                Message = fromCache ? "Using the last known versions" : "",
                Release = new ReleaseInfo
                {
                    Version = version,
                    Tag = tag,
                    Notes = !string.IsNullOrEmpty(mine?.Notes) ? mine!.Notes : entry.Notes,
                    NotesAr = !string.IsNullOrEmpty(mine?.NotesAr) ? mine!.NotesAr : entry.NotesAr,
                    Screenshots = entry.Screenshots ?? new List<string>(),
                    IconUrl = entry.IconUrl ?? "",
                    CardUrl = entry.CardUrl ?? "",
                    HeroCardUrl = entry.HeroCardUrl ?? "",
                    Prerelease = entry.Prerelease,
                    PublishedAt = ParseDate(!string.IsNullOrEmpty(mine?.Published) ? mine!.Published : entry.Published),
                    Assets = BuildAssets(repo, tag, asset, assetSha, assetSize, entry.Delta)
                }
            };
        }

        return results;
    }

    /// <summary>
    /// The files this version is offered as: the full package, and the patch update beside it
    /// when the catalog names one. The patch is only ever used from the exact version it was
    /// built against, so it is published with that version in its own record.
    /// </summary>
    private static List<ReleaseAsset> BuildAssets(
        string repo, string tag, string asset, string assetSha, long assetSize, CatalogDelta? delta)
    {
        var assets = new List<ReleaseAsset>
        {
            new ReleaseAsset
            {
                Name = asset,
                DownloadUrl = AssetUrl(repo, tag, asset),
                Digest = string.IsNullOrWhiteSpace(assetSha) ? null : "sha256:" + assetSha,
                Size = assetSize
            }
        };

        if (delta is not null && !string.IsNullOrWhiteSpace(delta.Asset) && delta.Size > 0)
        {
            assets.Add(new ReleaseAsset
            {
                Name = delta.Asset,
                DownloadUrl = AssetUrl(repo, tag, delta.Asset),
                Digest = string.IsNullOrWhiteSpace(delta.Sha256) ? null : "sha256:" + delta.Sha256,
                Size = delta.Size
            });
        }

        return assets;
    }

    /// <summary>
    /// A Windows package is a .zip whose name says Windows and does not say Mac. The two
    /// platforms publish into the same release, so this is the line between them.
    /// </summary>
    internal static bool IsWindowsPackage(string asset)
    {
        if (string.IsNullOrWhiteSpace(asset)) return false;
        if (!asset.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) return false;
        if (System.Text.RegularExpressions.Regex.IsMatch(asset, "mac|darwin|osx", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) return false;
        return System.Text.RegularExpressions.Regex.IsMatch(asset, "win", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    }

    /// <summary>
    /// Which package of an entry this install should take. The entry's downloads map is read
    /// first, under this platform's key. When the map, the key or its asset is absent the
    /// top-level fields are used, which are the Windows build and are kept for exactly this
    /// reason. An absent platform is never an error: it just means the older shape.
    /// </summary>
    internal static (string Asset, long Size, string Sha256) PickDownload(CatalogEntry entry, string platform, bool isPublic)
    {
        var asset = entry.Asset ?? "";
        var size = entry.Size;
        var sha = entry.Sha256 ?? "";
        var pubAsset = entry.PublicAsset ?? "";
        var pubSize = entry.PublicSize;
        var pubSha = entry.PublicSha256 ?? "";

        if (entry.Downloads is not null
            && entry.Downloads.TryGetValue(platform, out var mine)
            && mine is not null
            && !string.IsNullOrEmpty(mine.Asset))
        {
            asset = mine.Asset;
            size = mine.Size;
            sha = mine.Sha256 ?? "";
            pubAsset = mine.PublicAsset ?? "";
            pubSize = mine.PublicSize;
            pubSha = mine.PublicSha256 ?? "";
        }

        // An entry can name a separate download for the public channel. When it does, that
        // channel uses it; when it does not, the top-level fields are used.
        if (isPublic && !string.IsNullOrEmpty(pubAsset) && !string.IsNullOrWhiteSpace(pubSha))
        {
            return (pubAsset, pubSize, pubSha);
        }

        return (asset, size, sha);
    }

    private static void SaveCache(string repo, CatalogFile catalog)
    {
        try
        {
            Directory.CreateDirectory(CacheFolder);
            File.WriteAllText(CacheFile(repo), JsonSerializer.Serialize(catalog, JsonOptions));
        }
        catch (Exception ex)
        {
            Log.Warn($"Updates: the catalog could not be cached: {ex.Message}");
        }
    }

    /// <summary>
    /// What the catalogs saved on disk already say, with no network call at all. Used for the
    /// first frame of a launch: the rows are on screen before anything is fetched, instead of
    /// an empty page that fills in whenever a check happens to finish.
    /// </summary>
    public static Dictionary<string, ReleasesResult> CachedMany(IReadOnlyList<RegistryEntry> entries, string channel)
    {
        var results = new Dictionary<string, ReleasesResult>(StringComparer.OrdinalIgnoreCase);
        var wantsBeta = string.Equals(channel, "beta", StringComparison.OrdinalIgnoreCase);

        foreach (var group in entries.Where(e => e.HasRepo).GroupBy(e => e.Repo, StringComparer.OrdinalIgnoreCase))
        {
            var cached = LoadCache(group.Key);
            if (cached is null) continue;

            foreach (var pair in FromCatalog(group.Key, group.ToList(), cached, wantsBeta, fromCache: true))
            {
                results[pair.Key] = pair.Value;
            }
        }

        return results;
    }

    /// <summary>The saved answer for one app, for the detail page's first frame.</summary>
    public static ReleasesResult? CachedFor(RegistryEntry entry, string channel)
    {
        if (!entry.HasRepo) return null;

        var many = CachedMany(new[] { entry }, channel);
        return many.TryGetValue(entry.Id, out var result) ? result : null;
    }

    private static CatalogFile? LoadCache(string repo)
    {
        try
        {
            var path = CacheFile(repo);
            if (!File.Exists(path)) return null;
            return ParseCatalog(File.ReadAllText(path), repo);
        }
        catch (Exception ex)
        {
            Log.Warn($"Updates: the cached catalog could not be read: {ex.Message}");
            return null;
        }
    }

    // ---- 2. the release feed plus the checksums file ------------------------------------

    private static async Task<Dictionary<string, ReleasesResult>?> ReadFeedAsync(
        string repo,
        List<RegistryEntry> apps,
        bool wantsBeta,
        CancellationToken token)
    {
        string xml;
        try
        {
            xml = await GetStringAsync(AtomUrl(repo), token);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.Warn($"Updates: release feed for {repo} could not be read: {ex.Message}");
            return null;
        }

        var newest = NewestFeedEntry(xml);
        if (newest is null)
        {
            Log.Warn($"Updates: release feed for {repo} has no usable entries");
            return null;
        }

        var tag = newest.Value.Tag;
        var version = NormalizeTag(tag);
        if (string.IsNullOrEmpty(version))
        {
            return null;
        }

        var prerelease = version.Contains('-', StringComparison.Ordinal);
        if (prerelease && !wantsBeta)
        {
            return ForAll(apps, new ReleasesResult { NoRelease = true, Message = Localization.T("updates.betaonly") });
        }

        var checksums = await ReadChecksumsAsync(repo, tag, token);
        var results = new Dictionary<string, ReleasesResult>(StringComparer.OrdinalIgnoreCase);

        foreach (var app in apps)
        {
            var match = checksums.FirstOrDefault(pair =>
                pair.Key.StartsWith(app.Id + "-", StringComparison.OrdinalIgnoreCase));

            if (string.IsNullOrEmpty(match.Key))
            {
                results[app.Id] = new ReleasesResult { NoRelease = true, Message = Localization.T("updates.norelease") };
                continue;
            }

            results[app.Id] = new ReleasesResult
            {
                Release = new ReleaseInfo
                {
                    Version = version,
                    Tag = tag,
                    Notes = newest.Value.Notes,
                    NotesAr = newest.Value.NotesAr,
                    Prerelease = prerelease,
                    Assets = new List<ReleaseAsset>
                    {
                        new ReleaseAsset
                        {
                            Name = match.Key,
                            DownloadUrl = AssetUrl(repo, tag, match.Key),
                            Digest = string.IsNullOrEmpty(match.Value) ? null : "sha256:" + match.Value,
                            Size = 0
                        }
                    }
                }
            };
        }

        Log.Info($"Updates: {repo} answered from the release feed, newest {version}");
        return results;
    }

    private static (string Tag, string Notes, string NotesAr)? NewestFeedEntry(string xml)
    {
        try
        {
            var doc = XDocument.Parse(xml);
            XNamespace ns = "http://www.w3.org/2005/Atom";
            var root = doc.Root;
            if (root is null) return null;

            foreach (var entry in root.Elements(ns + "entry"))
            {
                var id = entry.Element(ns + "id")?.Value ?? "";
                var slash = id.LastIndexOf('/');
                if (slash < 0) continue;

                var tag = id[(slash + 1)..].Trim();
                if (string.IsNullOrEmpty(tag)) continue;

                var content = entry.Element(ns + "content")?.Value ?? "";

                // The feed carries one body, the release notes file. There is no separate
                // Arabic text here, so it stays empty and the page falls back to Notes.
                return (tag, PlainText(content), "");
            }

            return null;
        }
        catch (Exception ex)
        {
            Log.Warn($"Updates: release feed could not be parsed: {ex.Message}");
            return null;
        }
    }

    private static async Task<List<KeyValuePair<string, string>>> ReadChecksumsAsync(
        string repo,
        string tag,
        CancellationToken token)
    {
        var list = new List<KeyValuePair<string, string>>();
        try
        {
            var text = await GetStringAsync(ChecksumUrl(repo, tag), token);
            foreach (var line in text.Split('\n'))
            {
                var trimmed = line.Trim();
                if (trimmed.Length < 66) continue;

                var parts = trimmed.Split(new[] { ' ', '\t', '*' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2) continue;

                var hash = parts[0];
                var name = parts[parts.Length - 1];
                if (hash.Length != 64) continue;

                list.Add(new KeyValuePair<string, string>(name, hash.ToLowerInvariant()));
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.Warn($"Updates: checksums for {repo} {tag} could not be read: {ex.Message}");
        }

        return list;
    }

    // ---- helpers -----------------------------------------------------------------------

    private static async Task<string> GetStringAsync(string url, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd(UserAgent);
        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseContentRead, token);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(token);
    }

    private static Dictionary<string, ReleasesResult> ForAll(List<RegistryEntry> apps, ReleasesResult answer)
    {
        var results = new Dictionary<string, ReleasesResult>(StringComparer.OrdinalIgnoreCase);
        foreach (var app in apps)
        {
            results[app.Id] = answer;
        }

        return results;
    }

    private static string PlainText(string html)
    {
        if (string.IsNullOrWhiteSpace(html)) return "";
        var text = Regex.Replace(html, "<[^>]+>", "\n");
        text = WebUtility.HtmlDecode(text);
        var lines = text.Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.Length > 0);
        return string.Join("\n", lines);
    }

    private static DateTimeOffset? ParseDate(string text) =>
        DateTimeOffset.TryParse(text, out var value) ? value : null;

    public static string NormalizeTag(string tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return "";
        var value = tag.Trim();
        if (value.StartsWith("v", StringComparison.OrdinalIgnoreCase)) value = value[1..];
        return value;
    }

    public sealed class CatalogFile
    {
        public string Generated { get; set; } = "";
        public List<CatalogEntry> Apps { get; set; } = new();
    }

    public sealed class PlatformDownload
    {
        /// <summary>
        /// The version this platform's build is, which is not always the entry's own version:
        /// the Mac and the Windows build are made on different machines and one can be ahead.
        /// Empty on entries written before the platforms split.
        /// </summary>
        public string Version { get; set; } = "";
        public string Tag { get; set; } = "";
        public string Notes { get; set; } = "";
        public string NotesAr { get; set; } = "";
        public string Published { get; set; } = "";
        public string Asset { get; set; } = "";

        /// <summary>The patch update for this platform, when the release published one.</summary>
        public CatalogDelta? Delta { get; set; }
        public long Size { get; set; }
        public string Sha256 { get; set; } = "";
        public string Setup { get; set; } = "";
        public long SetupSize { get; set; }
        public string SetupSha256 { get; set; } = "";
        public string PublicAsset { get; set; } = "";
        public long PublicSize { get; set; }
        public string PublicSha256 { get; set; } = "";
        public string PublicSetup { get; set; } = "";
        public long PublicSetupSize { get; set; }
        public string PublicSetupSha256 { get; set; } = "";
    }

    public sealed class CatalogEntry
    {
        public string Id { get; set; } = "";
        public string Version { get; set; } = "";
        public string Tag { get; set; } = "";
        public string Asset { get; set; } = "";
        public long Size { get; set; }
        public string Sha256 { get; set; } = "";

        /// <summary>The public build's package, only on the Hub's own entry. Empty on every other app.</summary>
        public string PublicAsset { get; set; } = "";
        public long PublicSize { get; set; }
        public string PublicSha256 { get; set; } = "";

        /// <summary>Platforms this release has a build for, for example "windows-x64". May be absent.</summary>
        public List<string>? Platforms { get; set; }

        /// <summary>Per-platform packages. May be absent, and may lack this platform's key.</summary>
        public Dictionary<string, PlatformDownload>? Downloads { get; set; }

        /// <summary>
        /// The patch update published beside this version's package, when there is one. Absent on
        /// every entry written before deltas existed, which is why every read of it has to cope
        /// with null.
        /// </summary>
        public CatalogDelta? Delta { get; set; }
        public bool Prerelease { get; set; }
        public string Published { get; set; } = "";
        public string Notes { get; set; } = "";

        /// <summary>The same changelog in Arabic. Empty means the English one is shown.</summary>
        public string NotesAr { get; set; } = "";

        /// <summary>Image URLs published with the release, in the order they should be shown.</summary>
        public List<string> Screenshots { get; set; } = new();

        /// <summary>The icon published with the release, used before the app is installed.</summary>
        [JsonPropertyName("icon")]
        public string IconUrl { get; set; } = "";

        /// <summary>The app's card art, committed in the repository rather than attached to a
        /// release, so the picture on a card outlives a release that gets cleaned up.</summary>
        [JsonPropertyName("card")]
        public string CardUrl { get; set; } = "";

        /// <summary>The same art composed for the wide hero.</summary>
        [JsonPropertyName("heroCard")]
        public string HeroCardUrl { get; set; } = "";
    }
}

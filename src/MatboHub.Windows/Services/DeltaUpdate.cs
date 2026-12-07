using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using MatboHub.Models;

namespace MatboHub.Services;

/// <summary>One file in a delta: where it goes, what it was, and what it must become.</summary>
public sealed class DeltaFile
{
    [JsonPropertyName("path")] public string Path { get; set; } = "";
    [JsonPropertyName("size")] public long Size { get; set; }

    /// <summary>The hash the file must have after the patch. Every file in the package is listed.</summary>
    [JsonPropertyName("sha256")] public string Sha256 { get; set; } = "";

    /// <summary>The hash it had before, on the files that changed. Empty on the ones that did not.</summary>
    [JsonPropertyName("oldSha256")] public string OldSha256 { get; set; } = "";

    /// <summary>The patch inside the delta for this file. Empty when the file travels as it is.</summary>
    [JsonPropertyName("patch")] public string Patch { get; set; } = "";
}

/// <summary>The list a delta carries: which version it comes from, and every file it ends with.</summary>
public sealed class DeltaManifest
{
    [JsonPropertyName("format")] public int Format { get; set; }
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("version")] public string Version { get; set; } = "";
    [JsonPropertyName("from")] public string From { get; set; } = "";
    [JsonPropertyName("files")] public List<DeltaFile> Files { get; set; } = new();

    /// <summary>Files the new version no longer has. They are simply not carried over.</summary>
    [JsonPropertyName("removed")] public List<string> Removed { get; set; } = new();
}

/// <summary>A package rebuilt from a delta, ready for the installer.</summary>
public sealed class DeltaPackage
{
    public string Path { get; init; } = "";
    public string Sha256 { get; init; } = "";
    public long Size { get; init; }
}

/// <summary>
/// Building the new version's package out of the copy already on the machine and a small patch
/// file, so an update is a hundred kilobytes instead of twenty megabytes.
///
/// Nothing here trusts the download. Every file it reads is checked against the hash the manifest
/// says it had, every file it writes is checked against the hash the manifest says it must have,
/// and any mismatch at all abandons the delta and leaves the caller to download the full package.
/// A delta that cannot prove itself is not applied - a half-patched install is worse than a slow
/// one.
/// </summary>
public static class DeltaUpdate
{
    private const int Format = 1;

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = true
    };

    /// <summary>True when this release carries a delta from the version that is installed.</summary>
    public static ReleaseAsset? Find(ReleaseInfo release, string installedVersion)
    {
        if (string.IsNullOrWhiteSpace(installedVersion)) return null;
        var suffix = $"-from-{installedVersion}.delta";
        return release.Assets.FirstOrDefault(a => a.Name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Downloads the delta and rebuilds the package, or returns null with a reason in the log.
    /// The caller falls back to the full package on null.
    /// </summary>
    public static async Task<DeltaPackage?> BuildAsync(
        RegistryEntry entry,
        ReleaseInfo release,
        ReleaseAsset asset,
        string installedVersion,
        CancellationToken token)
    {
        var folder = InstallService.VersionFolder(entry.Id, installedVersion);
        if (!Directory.Exists(folder))
        {
            Log.Info($"Delta: {entry.Id} {installedVersion} is not on disk as a folder, using the full package");
            return null;
        }

        var work = Path.Combine(Log.DataDirectory, "downloads", $"{entry.Id}-{release.Version}-delta");
        var stage = Path.Combine(work, "stage");
        var package = Path.Combine(work, $"{entry.Id}-{release.Version}.zip");

        try
        {
            Directory.CreateDirectory(work);
            if (Directory.Exists(stage)) Directory.Delete(stage, recursive: true);

            var deltaFile = Path.Combine(work, asset.Name);
            var downloaded = await Download(asset, deltaFile, token);
            if (!downloaded) return null;

            DeltaManifest? manifest;
            using (var archive = ZipFile.OpenRead(deltaFile))
            {
                var entryInDelta = archive.Entries.FirstOrDefault(e => e.FullName.Equals("manifest.json", StringComparison.OrdinalIgnoreCase));
                if (entryInDelta is null)
                {
                    Log.Warn("Delta: the download has no manifest in it");
                    return null;
                }

                using var stream = entryInDelta.Open();
                manifest = await JsonSerializer.DeserializeAsync<DeltaManifest>(stream, Options, token);
            }

            if (manifest is null || manifest.Format != Format)
            {
                Log.Warn("Delta: the manifest is missing or in a format this Hub does not know");
                return null;
            }

            if (!string.Equals(manifest.Id, entry.Id, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(manifest.Version, release.Version, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(manifest.From, installedVersion, StringComparison.OrdinalIgnoreCase))
            {
                Log.Warn($"Delta: the manifest is for {manifest.Id} {manifest.From}->{manifest.Version}, not {entry.Id} {installedVersion}->{release.Version}");
                return null;
            }

            var rebuilt = await Rebuild(deltaFile, manifest, folder, stage, token);
            if (!rebuilt) return null;

            Directory.CreateDirectory(Path.GetDirectoryName(package)!);
            if (File.Exists(package)) File.Delete(package);
            ZipFile.CreateFromDirectory(stage, package, CompressionLevel.SmallestSize, includeBaseDirectory: false);

            var size = new FileInfo(package).Length;
            var sha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(package))).ToLowerInvariant();
            Log.Info($"Delta: rebuilt {entry.Id} {release.Version} from {installedVersion}, {size} bytes, {manifest.Files.Count} files");
            return new DeltaPackage { Path = package, Sha256 = sha, Size = size };
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex)
        {
            Log.Warn($"Delta: {entry.Id} {release.Version} could not be rebuilt ({ex.Message}), using the full package");
            return null;
        }
    }

    private static async Task<bool> Download(ReleaseAsset asset, string file, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(asset.DownloadUrl) || asset.Size <= 0)
        {
            Log.Warn("Delta: the catalog does not say where the delta is or how big it is");
            return false;
        }

        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        var path = await DownloadEngine.FetchAsync(http, asset.DownloadUrl, file, asset.Size, null, token);
        if (!string.IsNullOrEmpty(asset.Digest) && asset.Digest!.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
        {
            var wanted = asset.Digest["sha256:".Length..];
            var got = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(path, token))).ToLowerInvariant();
            if (!string.Equals(wanted, got, StringComparison.OrdinalIgnoreCase))
            {
                Log.Warn("Delta: the download did not match the hash the catalog published");
                return false;
            }
        }
        return true;
    }

    /// <summary>Writes every file of the new version into the stage folder, checking both hashes.</summary>
    private static async Task<bool> Rebuild(string deltaFile, DeltaManifest manifest, string installed, string stage, CancellationToken token)
    {
        Directory.CreateDirectory(stage);

        using var archive = ZipFile.OpenRead(deltaFile);

        foreach (var file in manifest.Files)
        {
            if (string.IsNullOrWhiteSpace(file.Path) || file.Path.Contains("..", StringComparison.Ordinal))
            {
                Log.Warn($"Delta: the manifest names a path that leaves the folder ({file.Path})");
                return false;
            }

            var target = Path.Combine(stage, file.Path);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);

            if (string.IsNullOrEmpty(file.Patch))
            {
                // Unchanged: carried over from the copy on disk, and still checked.
                var source = Path.Combine(installed, file.Path);
                if (!File.Exists(source))
                {
                    Log.Warn($"Delta: {file.Path} is not in the installed copy");
                    return false;
                }
                File.Copy(source, target, overwrite: true);
            }
            else
            {
                var source = Path.Combine(installed, file.Path);
                if (!File.Exists(source))
                {
                    // An added file has no old copy; an empty one is what the patch was built from.
                    if (!string.IsNullOrEmpty(file.OldSha256))
                    {
                        Log.Warn($"Delta: {file.Path} changed but is not in the installed copy");
                        return false;
                    }
                }
                else if (!string.IsNullOrEmpty(file.OldSha256))
                {
                    var actual = await HashAsync(source, token);
                    if (!string.Equals(actual, file.OldSha256, StringComparison.OrdinalIgnoreCase))
                    {
                        Log.Warn($"Delta: {file.Path} on disk is not the file the delta was built from");
                        return false;
                    }
                }

                var oldBytes = File.Exists(source) ? await File.ReadAllBytesAsync(source, token) : Array.Empty<byte>();
                var patchEntry = archive.GetEntry(file.Patch) ?? archive.Entries.FirstOrDefault(e => e.FullName.Equals(file.Patch, StringComparison.OrdinalIgnoreCase));
                if (patchEntry is null)
                {
                    Log.Warn($"Delta: the download is missing the patch for {file.Path}");
                    return false;
                }

                byte[] patchBytes;
                using (var stream = patchEntry.Open())
                using (var buffer = new MemoryStream())
                {
                    await stream.CopyToAsync(buffer, token);
                    patchBytes = buffer.ToArray();
                }

                if (!BSDiff.LooksLikePatch(patchBytes))
                {
                    Log.Warn($"Delta: the patch for {file.Path} is not one of ours");
                    return false;
                }

                var rebuilt = BSDiff.Patch(oldBytes, patchBytes);
                await File.WriteAllBytesAsync(target, rebuilt, token);
            }

            var produced = await HashAsync(target, token);
            if (!string.Equals(produced, file.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                Log.Warn($"Delta: {file.Path} came out wrong, so the delta is abandoned");
                return false;
            }
        }

        return true;
    }

    private static async Task<string> HashAsync(string path, CancellationToken token)
    {
        await using var stream = File.OpenRead(path);
        var hash = await SHA256.HashDataAsync(stream, token);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}

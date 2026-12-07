using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MatboHub.Models;

namespace MatboHub.Services;

public sealed class DownloadResult
{
    public bool Ok { get; init; }
    public bool Cancelled { get; init; }
    public string Message { get; init; } = "";
    public string Sha256 { get; init; } = "";
    public string? FilePath { get; init; }
    /// <summary>A short name for what went wrong, so the page can say it in its own language.</summary>
    public string Code { get; init; } = "";
}

/// <summary>
/// Downloads a release asset and refuses to hand it back unless its SHA-256 and its byte
/// size match what the release published. No checksum means no install.
///
/// The transfer itself lives in <see cref="DownloadEngine"/>: parts that retry from their own
/// last byte, a hash worked out while the file is written, and a speed measured from the bytes
/// arriving. This class is the part around it - the checksum, the resume state, the size check
/// and the publisher's signature - and it never starts a file again from zero because one part
/// of it was slow.
/// </summary>
public static class DownloadService
{
    private static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };
    private static readonly JsonSerializerOptions StateOptions = new() { WriteIndented = true };

    public static async Task<DownloadResult> DownloadAndVerifyAsync(
        ReleaseInfo release,
        ReleaseAsset asset,
        string tempDir,
        IProgress<DownloadProgress>? progress,
        CancellationToken token)
    {
        Directory.CreateDirectory(tempDir);
        var file = Path.Combine(tempDir, asset.Name);
        var statePath = file + ".state.json";

        try
        {
            // The checksum comes first, because the resume state is keyed on it: a partial
            // download of a different build must never be continued.
            var expected = NormalizeDigest(asset.Digest);
            if (string.IsNullOrEmpty(expected))
            {
                expected = await FetchChecksumAsync(release, asset.Name, token);
            }

            if (string.IsNullOrEmpty(expected))
            {
                return new DownloadResult { Message = "This release publishes no checksum, so it will not be installed", Code = "no_checksum" };
            }

            LoadState(statePath, asset, expected);
            SaveState(statePath, asset, expected);

            var total = 0L;
            var ranged = false;
            try
            {
                total = await ProbeTotalAsync(asset.DownloadUrl, token);
                ranged = total > 0 && (asset.Size <= 0 || asset.Size == total);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                Log.Info($"Download: no range support for {asset.Name} ({ex.Message}), using one stream");
            }

            var sha = ranged
                ? await DownloadEngine.FetchAsync(Http, asset.DownloadUrl, file, total, progress, token)
                : await DownloadEngine.FetchSingleAsync(Http, asset.DownloadUrl, file,
                    asset.Size > 0 ? asset.Size : 0, progress, token);

            var actualSize = new FileInfo(file).Length;
            if (asset.Size > 0 && actualSize != asset.Size)
            {
                Log.Warn($"Download: {asset.Name} is {actualSize} bytes but the release says {asset.Size}");
                CleanParts(file, statePath);
                TryDelete(file);
                return new DownloadResult
                {
                    Message = $"Size mismatch: the release says {asset.Size} bytes, the file is {actualSize}"
                };
            }

            progress?.Report(new DownloadProgress(actualSize, actualSize, 0, TimeSpan.Zero, DownloadStage.Checking));

            if (!string.Equals(expected, sha, StringComparison.OrdinalIgnoreCase))
            {
                // The bytes are not the bytes. One clean attempt from an empty folder, then the
                // file is refused - a second identical failure means the release is wrong, not
                // the connection.
                Log.Warn($"Download: hash mismatch for {asset.Name}: expected {expected}, got {sha}");
                CleanParts(file, statePath);
                TryDelete(file);

                sha = await DownloadEngine.FetchAsync(Http, asset.DownloadUrl, file, total, progress, token);
                if (!string.Equals(expected, sha, StringComparison.OrdinalIgnoreCase))
                {
                    Log.Warn($"Download: {asset.Name} failed its hash twice, expected {expected}, got {sha}");
                    CleanParts(file, statePath);
                    TryDelete(file);
                    return new DownloadResult { Message = $"Checksum mismatch: expected {expected}, got {sha}" };
                }

                Log.Info($"Download: {asset.Name} verified on the second attempt, sha256 {sha}");
            }

            CleanParts(file, statePath);
            Log.Info($"Download: {asset.Name} verified, sha256 {sha}");

            if (!SignaturePolicy.Verify(file, out var sigReason))
            {
                TryDelete(file);
                return new DownloadResult { Message = sigReason };
            }

            return new DownloadResult { Ok = true, Sha256 = sha, FilePath = file };
        }
        catch (OperationCanceledException)
        {
            // A cancelled download keeps its parts on purpose, so the next attempt resumes.
            Log.Info($"Download: {asset.Name} was cancelled, its parts stay for the next try");
            throw;
        }
        catch (DownloadFailedException ex)
        {
            Log.Warn($"Download: {asset.Name} stopped: {ex.Message}");
            return new DownloadResult { Message = ex.Message };
        }
        catch (Exception ex)
        {
            Log.Error($"Download failed for {asset.Name}", ex);
            return new DownloadResult { Message = $"Download failed: {ex.Message}" };
        }
    }

    // ---- resume state ------------------------------------------------------------------

    private sealed class DownloadState
    {
        public string Asset { get; set; } = "";
        public long Size { get; set; }
        public string Sha256 { get; set; } = "";
    }

    /// <summary>
    /// Keeps the parts when they belong to this exact asset and checksum, and throws them away
    /// when they do not, so a resumed download can never stitch two different builds together.
    /// </summary>
    private static void LoadState(string statePath, ReleaseAsset asset, string expected)
    {
        try
        {
            if (!File.Exists(statePath)) return;

            var saved = JsonSerializer.Deserialize<DownloadState>(File.ReadAllText(statePath), StateOptions);
            var same = saved is not null
                       && string.Equals(saved.Asset, asset.Name, StringComparison.OrdinalIgnoreCase)
                       && string.Equals(saved.Sha256, expected, StringComparison.OrdinalIgnoreCase)
                       && (asset.Size <= 0 || saved.Size == asset.Size);

            if (same)
            {
                Log.Info($"Download: {asset.Name} continues from the parts of an earlier attempt");
                return;
            }

            Log.Info($"Download: the saved state for {asset.Name} is not this build, starting clean");
            CleanParts(Path.Combine(Path.GetDirectoryName(statePath) ?? "", asset.Name), statePath);
        }
        catch (Exception ex)
        {
            Log.Warn($"Download: the saved state could not be read ({ex.Message}), starting clean");
            CleanParts(Path.Combine(Path.GetDirectoryName(statePath) ?? "", asset.Name), statePath);
        }
    }

    private static void SaveState(string statePath, ReleaseAsset asset, string expected)
    {
        try
        {
            SafeFile.WriteAll(statePath,
                JsonSerializer.Serialize(new DownloadState { Asset = asset.Name, Size = asset.Size, Sha256 = expected },
                    StateOptions));
        }
        catch (Exception ex)
        {
            Log.Warn($"Download: the resume state could not be saved ({ex.Message})");
        }
    }

    private static void CleanParts(string file, string statePath)
    {
        try
        {
            var folder = Path.GetDirectoryName(file) ?? "";
            var name = Path.GetFileName(file);
            if (Directory.Exists(folder))
            {
                foreach (var stale in Directory.GetFiles(folder, name + ".part*"))
                {
                    TryDelete(stale);
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Download: the part files could not be cleaned up ({ex.Message})");
        }

        TryDelete(statePath);
    }

    /// <summary>Asks for a single byte and reads how much there is. Zero means no ranges.</summary>
    private static async Task<long> ProbeTotalAsync(string url, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Range = new RangeHeaderValue(0, 0);

        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        if (response.StatusCode != HttpStatusCode.PartialContent) return 0;

        var range = response.Content.Headers.ContentRange;
        if (range is null || !range.HasLength || range.Length is null) return 0;

        return range.Length.Value;
    }

    private static async Task<string> FetchChecksumAsync(ReleaseInfo release, string assetName, CancellationToken token)
    {
        var checksum = release.ChecksumAsset();
        if (checksum is null || string.IsNullOrWhiteSpace(checksum.DownloadUrl)) return "";

        try
        {
            var text = await Http.GetStringAsync(checksum.DownloadUrl, token);
            foreach (var line in text.Split('\n'))
            {
                var trimmed = line.Trim();
                if (trimmed.Length == 0) continue;
                if (!trimmed.Contains(assetName, StringComparison.OrdinalIgnoreCase)) continue;

                var first = trimmed.Split(' ', '\t', '*')[0].Trim();
                if (first.Length == 64) return first.ToLowerInvariant();
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.Warn($"Download: SHA256SUMS.txt could not be read ({ex.Message})");
        }

        return "";
    }

    private static string NormalizeDigest(string? digest)
    {
        if (string.IsNullOrWhiteSpace(digest)) return "";
        var value = digest.Trim();

        // GitHub sends "sha256:abc..."; the file holds the bare hex.
        var colon = value.IndexOf(':');
        if (colon >= 0) value = value[(colon + 1)..];

        return value.Trim().ToLowerInvariant();
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // Nothing to do: the next attempt writes over it.
        }
    }
}

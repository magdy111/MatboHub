using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MatboHub.Models;

namespace MatboHub.Services;

public sealed class DownloadResult
{
    public bool Ok { get; init; }
    public string Message { get; init; } = "";
    public string Sha256 { get; init; } = "";
    public string? FilePath { get; init; }
}

/// <summary>
/// Downloads a release asset and refuses to hand it back unless its SHA-256 and its byte
/// size match what the release published. No checksum means no install.
///
/// Two things make it survive a poor connection. The file comes down in parallel ranged
/// parts when the server supports ranges, and every part is kept on disk with its byte
/// offsets in a small state file, so a download that stops resumes where it stopped
/// instead of starting over. Both are best effort: no range support, a part that fails,
/// or a hash that does not match all fall back to a plain single stream.
/// </summary>
public static class DownloadService
{
    private static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };
    private static readonly JsonSerializerOptions StateOptions = new() { WriteIndented = true };

    private const long ParallelThreshold = 4 * 1024 * 1024;
    private const int MaxParts = 8;
    private const long PartSize = 2 * 1024 * 1024;

    public static async Task<DownloadResult> DownloadAndVerifyAsync(
        ReleaseInfo release,
        ReleaseAsset asset,
        string tempDir,
        IProgress<double>? progress,
        CancellationToken token)
    {
        Directory.CreateDirectory(tempDir);
        var file = Path.Combine(tempDir, asset.Name);
        var statePath = file + ".state.json";

        try
        {
            // The checksum comes first now, because the resume state is keyed on it: a
            // partial download of a different build must never be continued.
            var expected = NormalizeDigest(asset.Digest);
            if (string.IsNullOrEmpty(expected))
            {
                expected = await FetchChecksumAsync(release, asset.Name, token);
            }

            if (string.IsNullOrEmpty(expected))
            {
                return new DownloadResult { Message = "This release publishes no checksum, so it will not be installed" };
            }

            var state = LoadState(statePath, asset, expected);

            var ranged = false;
            long total = 0;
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
                ranged = false;
            }

            var completed = false;
            if (ranged)
            {
                completed = await DownloadPartsAsync(asset, file, state, statePath, total, progress, token);
            }

            if (!completed)
            {
                // The parts stay: a connection that dropped is the case the resume is for.
                Log.Info($"Download: {asset.Name} is going down as a single stream, its parts are kept");
                TryDelete(file);
                var single = await DownloadSingleAsync(asset, file, progress, token);
                if (!single)
                {
                    return new DownloadResult { Message = "Download failed" };
                }
            }

            var actualSize = new FileInfo(file).Length;
            if (asset.Size > 0 && actualSize != asset.Size)
            {
                TryDelete(file);
                CleanParts(file, statePath);
                return new DownloadResult { Message = $"Size mismatch: the release says {asset.Size} bytes, the file is {actualSize}" };
            }

            var sha = await ComputeSha256Async(file, token);
            if (!string.Equals(expected, sha, StringComparison.OrdinalIgnoreCase))
            {
                Log.Warn($"Download: hash mismatch for {asset.Name}: expected {expected}, got {sha}");

                if (ranged)
                {
                    // The parts may have been joined wrongly. One plain attempt before
                    // telling the person the file is bad.
                    Log.Info($"Download: retrying {asset.Name} as one stream after a mismatch");
                    CleanParts(file, statePath);
                    TryDelete(file);
                    if (await DownloadSingleAsync(asset, file, progress, token))
                    {
                        sha = await ComputeSha256Async(file, token);
                        if (string.Equals(expected, sha, StringComparison.OrdinalIgnoreCase))
                        {
                            Log.Info($"Download: {asset.Name} verified on the single-stream retry, sha256 {sha}");
                            if (!SignaturePolicy.Verify(file, out var retrySigReason))
                            {
                                TryDelete(file);
                                return new DownloadResult { Message = retrySigReason };
                            }

                            return new DownloadResult { Ok = true, Sha256 = sha, FilePath = file };
                        }
                    }
                }

                TryDelete(file);
                CleanParts(file, statePath);
                return new DownloadResult { Message = $"Checksum mismatch: expected {expected}, got {sha}" };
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
        catch (Exception ex)
        {
            Log.Error($"Download failed for {asset.Name}", ex);
            return new DownloadResult { Message = $"Download failed: {ex.Message}" };
        }
    }

    // ---- resume state ------------------------------------------------------------------

    private sealed class PartState
    {
        public long Start { get; set; }
        public long End { get; set; }
    }

    private sealed class DownloadState
    {
        public string Asset { get; set; } = "";
        public long Size { get; set; }
        public string Sha256 { get; set; } = "";
        public List<PartState> Parts { get; set; } = new();
    }

    private static string PartPath(string file, int index) => file + ".part" + index;

    /// <summary>
    /// Returns the state to continue from. A state that does not belong to this exact
    /// asset and checksum is thrown away, parts included, so a resumed download can never
    /// stitch two different builds together.
    /// </summary>
    private static DownloadState LoadState(string statePath, ReleaseAsset asset, string expected)
    {
        try
        {
            if (File.Exists(statePath))
            {
                var json = File.ReadAllText(statePath);
                var saved = JsonSerializer.Deserialize<DownloadState>(json, StateOptions);
                var sameAsset = saved is not null
                    && string.Equals(saved.Asset, asset.Name, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(saved.Sha256, expected, StringComparison.OrdinalIgnoreCase)
                    && (asset.Size <= 0 || saved.Size == asset.Size);

                if (sameAsset && saved!.Parts.Count > 0)
                {
                    var bytes = 0L;
                    for (var index = 0; index < saved.Parts.Count; index++)
                    {
                        var part = saved.Parts[index];
                        var path = PartPath(Path.Combine(Path.GetDirectoryName(statePath) ?? "", asset.Name), index);
                        if (File.Exists(path))
                        {
                            var length = new FileInfo(path).Length;
                            var wanted = part.End - part.Start + 1;
                            bytes += Math.Min(length, wanted);
                        }
                    }

                    Log.Info($"Download: resuming {asset.Name} at {bytes} bytes from a previous attempt");
                    return saved;
                }

                Log.Info($"Download: the saved state for {asset.Name} does not match this build, starting clean");
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Download: the saved state could not be read ({ex.Message}), starting clean");
        }

        return new DownloadState { Asset = asset.Name, Size = asset.Size, Sha256 = expected };
    }

    private static void SaveState(string statePath, DownloadState state)
    {
        try
        {
            SafeFile.WriteAll(statePath, JsonSerializer.Serialize(state, StateOptions));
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

    // ---- ranged download with resume ----------------------------------------------------

    private static async Task<bool> DownloadPartsAsync(
        ReleaseAsset asset,
        string file,
        DownloadState state,
        string statePath,
        long total,
        IProgress<double>? progress,
        CancellationToken token)
    {
        try
        {
            if (state.Parts.Count == 0)
            {
                var parts = (int)Math.Clamp(total / PartSize, 1, MaxParts);
                if (total < ParallelThreshold) parts = 1;

                var chunk = (total + parts - 1) / parts;
                for (var index = 0; index < parts; index++)
                {
                    var start = index * chunk;
                    if (start >= total) break;
                    state.Parts.Add(new PartState { Start = start, End = Math.Min(total - 1, start + chunk - 1) });
                }

                SaveState(statePath, state);
            }

            var alreadyHave = 0L;
            for (var index = 0; index < state.Parts.Count; index++)
            {
                var path = PartPath(file, index);
                if (!File.Exists(path)) continue;
                var wanted = state.Parts[index].End - state.Parts[index].Start + 1;
                alreadyHave += Math.Min(new FileInfo(path).Length, wanted);
            }

            var counter = new ProgressCounter(total, progress, alreadyHave);
            var tasks = new List<Task>();

            for (var index = 0; index < state.Parts.Count; index++)
            {
                var part = state.Parts[index];
                var path = PartPath(file, index);
                var wanted = part.End - part.Start + 1;

                var have = File.Exists(path) ? new FileInfo(path).Length : 0;
                if (have > wanted)
                {
                    TryDelete(path);
                    have = 0;
                }

                if (have == wanted) continue;

                var from = part.Start + have;
                var to = part.End;
                tasks.Add(Task.Run(() => DownloadPartAsync(asset.DownloadUrl, path, from, to, counter, token), token));
            }

            if (tasks.Count == 0)
            {
                Log.Info($"Download: every part of {asset.Name} was already on disk");
            }
            else
            {
                await Task.WhenAll(tasks);
                SaveState(statePath, state);
            }

            // Join the parts, in order, into the real file.
            using (var output = File.Create(file))
            {
                for (var index = 0; index < state.Parts.Count; index++)
                {
                    var path = PartPath(file, index);
                    if (!File.Exists(path))
                    {
                        Log.Info($"Download: part {index} of {asset.Name} is missing, starting over");
                        return false;
                    }

                    using var input = File.OpenRead(path);
                    await input.CopyToAsync(output, token);
                }
            }

            var assembled = new FileInfo(file).Length;
            if (assembled != total)
            {
                Log.Info($"Download: joined {assembled} bytes of {asset.Name} but expected {total}, starting over");
                TryDelete(file);
                return false;
            }

            Log.Info($"Download: {asset.Name} came down in {state.Parts.Count} part(s)");
            return true;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.Info($"Download: the ranged attempt for {asset.Name} stopped ({ex.Message}), using one stream");
            return false;
        }
    }

    private static async Task DownloadPartAsync(
        string url,
        string path,
        long from,
        long to,
        ProgressCounter counter,
        CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Range = new RangeHeaderValue(from, to);

        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        if (response.StatusCode != HttpStatusCode.PartialContent)
        {
            throw new InvalidOperationException($"range request answered {(int)response.StatusCode}");
        }

        await using var input = await response.Content.ReadAsStreamAsync(token);
        await using var output = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.None);

        var buffer = new byte[81920];
        int read;
        while ((read = await IdleRead.ReadAsync(input, buffer.AsMemory(0, buffer.Length), IdleRead.DefaultIdle, token)) > 0)
        {
            await output.WriteAsync(buffer.AsMemory(0, read), token);
            counter.Add(read);
        }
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

    // ---- one stream ---------------------------------------------------------------------

    private static async Task<bool> DownloadSingleAsync(
        ReleaseAsset asset,
        string file,
        IProgress<double>? progress,
        CancellationToken token)
    {
        try
        {
            using var response = await Http.GetAsync(asset.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, token);
            if (!response.IsSuccessStatusCode)
            {
                Log.Warn($"Download: {asset.Name} answered {(int)response.StatusCode}");
                return false;
            }

            var total = response.Content.Headers.ContentLength ?? asset.Size;
            var counter = new ProgressCounter(total, progress, 0);
            var buffer = new byte[81920];

            using (var input = await response.Content.ReadAsStreamAsync(token))
            using (var output = File.Create(file))
            {
                int read;
                while ((read = await IdleRead.ReadAsync(input, buffer.AsMemory(0, buffer.Length), IdleRead.DefaultIdle, token)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, read), token);
                    counter.Add(read);
                }
            }

            return true;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.Warn($"Download: one stream failed for {asset.Name}: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// One counter for the whole download, starting from what was already on disk, so the
    /// bar shows overall progress and picks up where a stopped download left off.
    /// </summary>
    private sealed class ProgressCounter
    {
        private readonly long _total;
        private readonly IProgress<double>? _progress;
        private long _written;

        public ProgressCounter(long total, IProgress<double>? progress, long alreadyHave)
        {
            _total = total;
            _progress = progress;
            _written = alreadyHave;
            Report();
        }

        public void Add(long bytes)
        {
            Interlocked.Add(ref _written, bytes);
            Report();
        }

        private void Report()
        {
            if (_progress is null || _total <= 0) return;
            var value = Math.Clamp((double)Interlocked.Read(ref _written) / _total, 0, 1);
            _progress.Report(value);
        }
    }

    // ---- verification -------------------------------------------------------------------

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
                if (trimmed.Contains(assetName, StringComparison.OrdinalIgnoreCase))
                {
                    var first = trimmed.Split(' ', '\t', '*')[0].Trim();
                    if (first.Length == 64) return first.ToLowerInvariant();
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Checksum file could not be read: {ex.Message}");
        }

        return "";
    }

    private static string NormalizeDigest(string? digest)
    {
        if (string.IsNullOrWhiteSpace(digest)) return "";
        var value = digest.Trim();
        if (value.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) value = value["sha256:".Length..];
        return value.Length == 64 ? value.ToLowerInvariant() : "";
    }

    private static async Task<string> ComputeSha256Async(string path, CancellationToken token)
    {
        await using var stream = File.OpenRead(path);
        var hash = await SHA256.HashDataAsync(stream, token);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // a file left behind is a mess, not a failure
        }
    }
}

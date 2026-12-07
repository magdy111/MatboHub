using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace MatboHub.Services;

/// <summary>What a transfer is doing, in the terms a person watching it cares about.</summary>
public enum DownloadStage
{
    /// <summary>Bytes are arriving.</summary>
    Transfer,

    /// <summary>Every part is here; the file is being put together and read for its hash.</summary>
    Joining,

    /// <summary>The file is complete and its hash is being compared.</summary>
    Checking
}

/// <summary>Where a transfer is: the bytes, the speed they are arriving at, and how long is left.</summary>
public readonly record struct DownloadProgress(
    long BytesDone,
    long Total,
    double BytesPerSecond,
    TimeSpan? TimeLeft,
    DownloadStage Stage)
{
    public double Fraction => Total <= 0 ? 0 : Math.Clamp((double)BytesDone / Total, 0, 1);
}

/// <summary>The transfer stopped and will not be retried any more. The message is for a person.</summary>
public sealed class DownloadFailedException : Exception
{
    public DownloadFailedException(string message) : base(message) { }
}

/// <summary>
/// The transfer itself: the bytes, and only the bytes.
///
/// It plans the file into parts and keeps every part on disk, so a part that fails carries on
/// from its own last byte instead of starting again, and only that part is retried - never the
/// whole file. It hashes what it writes, so a finished file is never read a second time to work
/// out what it is. And it reports a speed and a time left measured from the bytes that actually
/// arrived, not from the average since the beginning, because an average hides exactly the stall
/// that makes a download look dead.
/// </summary>
public static class DownloadEngine
{
    public const long PartSize = 2 * 1024 * 1024;
    public const long ParallelThreshold = 4 * 1024 * 1024;
    public const int MaxParts = 8;

    /// <summary>How many times one part is tried before the download is called failed.</summary>
    public static int PartAttempts { get; set; } = 6;

    /// <summary>How many times a server that cannot do ranges is tried from the beginning.</summary>
    public const int SingleAttempts = 3;

    /// <summary>
    /// No bytes for this long counts as a dead connection, and that part retries. Settable so a
    /// test can wait two seconds instead of twenty.
    /// </summary>
    public static TimeSpan Idle { get; set; } = TimeSpan.FromSeconds(20);

    /// <summary>The window the speed is measured over. Short enough to show a stall.</summary>
    public static readonly TimeSpan SpeedWindow = TimeSpan.FromSeconds(4);

    private const int BufferSize = 1 << 16;

    /// <summary>One stretch of the file, half open on the server and inclusive here.</summary>
    public readonly record struct Part(int Index, long Start, long End)
    {
        public long Length => End - Start + 1;
    }

    public static string PartPath(string file, int index) => file + ".part" + index;

    /// <summary>
    /// The parts a file of this size comes down in. The same size always gives the same plan,
    /// which is what lets a second run pick up the parts the first one left behind.
    /// </summary>
    public static List<Part> Plan(long total)
    {
        var count = total < ParallelThreshold ? 1 : (int)Math.Clamp(total / PartSize, 1, MaxParts);
        var chunk = (total + count - 1) / count;

        var parts = new List<Part>();
        for (var index = 0; index < count; index++)
        {
            var start = index * chunk;
            if (start >= total) break;
            parts.Add(new Part(index, start, Math.Min(total - 1, start + chunk - 1)));
        }

        return parts;
    }

    /// <summary>
    /// Fetches the file in parts and returns its SHA-256, worked out while the parts were being
    /// put together. A part that fails is retried from its own last byte; the file is never
    /// started again from zero because one part of it was slow.
    /// </summary>
    public static async Task<string> FetchAsync(
        HttpClient http,
        string url,
        string file,
        long total,
        IProgress<DownloadProgress>? progress,
        CancellationToken token)
    {
        if (total <= 0) throw new DownloadFailedException("the release did not say how big the file is");

        var parts = Plan(total);
        var meter = new SpeedMeter(total, parts.Count, progress);

        for (var index = 0; index < parts.Count; index++)
        {
            var part = parts[index];
            meter.Set(index, Math.Min(LengthOf(PartPath(file, index)), part.Length));
        }

        var tasks = new List<Task>(parts.Count);
        foreach (var part in parts)
        {
            tasks.Add(FetchPartAsync(http, url, file, part, meter, token));
        }

        await Task.WhenAll(tasks);

        meter.Stage(DownloadStage.Joining);
        return await JoinAsync(file, parts, token);
    }

    private static async Task FetchPartAsync(
        HttpClient http,
        string url,
        string file,
        Part part,
        SpeedMeter meter,
        CancellationToken token)
    {
        var path = PartPath(file, part.Index);

        for (var attempt = 1; ; attempt++)
        {
            var have = LengthOf(path);
            if (have > part.Length)
            {
                // Longer than the part can be, so it is not this file's bytes.
                TryDelete(path);
                have = 0;
            }

            meter.Set(part.Index, have);
            if (have == part.Length) return;

            try
            {
                await OnePartAsync(http, url, path, part, have, meter, token);
                return;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                if (attempt >= PartAttempts)
                {
                    throw new DownloadFailedException(
                        $"part {part.Index + 1} of {meter.PartCount} stopped after {attempt} tries: {ex.Message}");
                }

                Log.Warn($"Download: part {part.Index + 1} stopped at {LengthOf(path)} bytes " +
                         $"({ex.GetType().Name}: {ex.Message}), trying again from there");
                await Task.Delay(Backoff(attempt), token);
            }
        }
    }

    /// <summary>One attempt at one part, from the byte it already has to the end of the part.</summary>
    private static async Task OnePartAsync(
        HttpClient http,
        string url,
        string path,
        Part part,
        long have,
        SpeedMeter meter,
        CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Range = new RangeHeaderValue(part.Start + have, part.End);

        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        if (response.StatusCode != HttpStatusCode.PartialContent)
        {
            throw new InvalidOperationException($"the server answered {(int)response.StatusCode} to a range request");
        }

        await using var input = await response.Content.ReadAsStreamAsync(token);
        await using var output = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.None,
            BufferSize, useAsync: true);

        var buffer = new byte[BufferSize];
        var left = part.Length - have;

        while (left > 0)
        {
            var want = (int)Math.Min(buffer.Length, left);
            var read = await IdleRead.ReadAsync(input, buffer.AsMemory(0, want), Idle, token);
            if (read <= 0) break;

            await output.WriteAsync(buffer.AsMemory(0, read), token);
            meter.Add(part.Index, read);
            left -= read;
        }

        await output.FlushAsync(token);

        if (left > 0)
        {
            throw new IOException($"the connection ended {left} bytes short of the part");
        }
    }

    /// <summary>
    /// Puts the parts together and hashes them on the way through, so the finished file is
    /// known to be the right one without being read again.
    /// </summary>
    private static async Task<string> JoinAsync(string file, List<Part> parts, CancellationToken token)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[BufferSize];

        await using (var output = new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.None,
                         BufferSize, useAsync: true))
        {
            foreach (var part in parts)
            {
                var path = PartPath(file, part.Index);
                if (!File.Exists(path))
                {
                    throw new DownloadFailedException($"part {part.Index + 1} of {parts.Count} is missing after the transfer");
                }

                await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                    BufferSize, useAsync: true);

                int read;
                while ((read = await input.ReadAsync(buffer.AsMemory(), token)) > 0)
                {
                    hash.AppendData(buffer, 0, read);
                    await output.WriteAsync(buffer.AsMemory(0, read), token);
                }
            }
        }

        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    /// <summary>
    /// The path for a server that cannot answer a range request: one stream, hashed as it is
    /// written, and started again only if the connection itself fails. There is no way to
    /// resume a server that will not serve a range, so this is the fallback, not the route.
    /// </summary>
    public static async Task<string> FetchSingleAsync(
        HttpClient http,
        string url,
        string file,
        long total,
        IProgress<DownloadProgress>? progress,
        CancellationToken token)
    {
        var meter = new SpeedMeter(total, 1, progress);

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await OneStreamAsync(http, url, file, total, meter, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                if (attempt >= SingleAttempts)
                {
                    throw new DownloadFailedException($"the download stopped after {attempt} tries: {ex.Message}");
                }

                Log.Warn($"Download: the single stream stopped ({ex.GetType().Name}: {ex.Message}), " +
                         $"trying again ({attempt} of {SingleAttempts})");
                await Task.Delay(Backoff(attempt), token);
            }
        }
    }

    private static async Task<string> OneStreamAsync(
        HttpClient http,
        string url,
        string file,
        long total,
        SpeedMeter meter,
        CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();

        await using var input = await response.Content.ReadAsStreamAsync(token);
        await using var output = new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.None,
            BufferSize, useAsync: true);

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[BufferSize];
        var done = 0L;

        int read;
        while ((read = await IdleRead.ReadAsync(input, buffer.AsMemory(0, buffer.Length), Idle, token)) > 0)
        {
            hash.AppendData(buffer, 0, read);
            await output.WriteAsync(buffer.AsMemory(0, read), token);
            done += read;
            meter.Set(0, done);
        }

        await output.FlushAsync(token);

        if (total > 0 && done != total)
        {
            throw new IOException($"the connection ended at {done} of {total} bytes");
        }

        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    private static TimeSpan Backoff(int attempt) =>
        TimeSpan.FromMilliseconds(Math.Min(4000, 250 * (1 << Math.Min(attempt - 1, 4))));

    private static long LengthOf(string path)
    {
        try
        {
            return File.Exists(path) ? new FileInfo(path).Length : 0;
        }
        catch
        {
            return 0;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // A file that cannot be removed is retried by the next attempt writing over it.
        }
    }

    /// <summary>
    /// Counts the bytes and turns them into a speed and a time left. The speed is measured over
    /// a short window rather than the whole download, so a part that stalls shows up as a speed
    /// that falls instead of an average that hides it.
    /// </summary>
    private sealed class SpeedMeter
    {
        private readonly long _total;
        private readonly long[] _bytes;
        private readonly IProgress<DownloadProgress>? _sink;
        private readonly object _gate = new();
        private readonly Queue<(long Ticks, long Bytes)> _samples = new();
        private readonly Stopwatch _clock = Stopwatch.StartNew();

        private DownloadStage _stage = DownloadStage.Transfer;
        private long _lastReport;

        public SpeedMeter(long total, int partCount, IProgress<DownloadProgress>? sink)
        {
            _total = total;
            _bytes = new long[Math.Max(1, partCount)];
            _sink = sink;
        }

        public int PartCount => _bytes.Length;

        public void Set(int part, long value)
        {
            lock (_gate)
            {
                if (part < 0 || part >= _bytes.Length) return;
                _bytes[part] = value;
                Report();
            }
        }

        public void Add(int part, long bytes)
        {
            lock (_gate)
            {
                if (part < 0 || part >= _bytes.Length) return;
                _bytes[part] += bytes;
                Report();
            }
        }

        public void Stage(DownloadStage stage)
        {
            lock (_gate)
            {
                _stage = stage;
                Report(force: true);
            }
        }

        private void Report(bool force = false)
        {
            if (_sink is null) return;

            var done = 0L;
            foreach (var value in _bytes) done += value;

            var now = _clock.Elapsed.Ticks;
            _samples.Enqueue((now, done));

            // Keep one sample older than the window so the window always has a left edge.
            var floor = now - SpeedWindow.Ticks;
            while (_samples.Count > 2 && _samples.Peek().Ticks < floor) _samples.Dequeue();

            if (!force && now - _lastReport < TimeSpan.TicksPerMillisecond * 200) return;
            _lastReport = now;

            var oldest = _samples.Peek();
            var seconds = (now - oldest.Ticks) / (double)TimeSpan.TicksPerSecond;
            var speed = seconds > 0.15 ? (done - oldest.Bytes) / seconds : 0;

            TimeSpan? left = null;
            if (speed > 1024 && _total > done)
            {
                left = TimeSpan.FromSeconds((_total - done) / speed);
            }

            try
            {
                _sink.Report(new DownloadProgress(done, _total, speed, left, _stage));
            }
            catch (Exception ex)
            {
                Log.Warn($"Download: the progress could not be reported ({ex.Message})");
            }
        }
    }
}

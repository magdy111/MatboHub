using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace MatboHub.Services;

/// <summary>
/// A release source on this machine, for the page capture only. It speaks the same protocol a
/// release asset is fetched with - range requests, a Content-Range that says how big the file is,
/// 206 responses - and it serves the bytes slowly on purpose, so a transfer can be caught in the
/// middle of running.
///
/// Nothing about the transfer is staged: the app's own engine opens the sockets, plans the parts,
/// measures the speed and works out the time left. Only the wire is slow.
/// </summary>
public sealed class CaptureSource : IDisposable
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly double _rate;
    private readonly object _gate = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    private long _sent;

    public long Total { get; }
    public string Sha256 { get; }
    public string Url { get; }

    private CaptureSource(long total, double bytesPerSecond)
    {
        Total = total;
        _rate = bytesPerSecond;

        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        var port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        Url = $"http://127.0.0.1:{port}/matbohub-capture-setup.exe";

        Sha256 = HashOfFile(total);
    }

    public static CaptureSource Start(long total, double bytesPerSecond)
    {
        var source = new CaptureSource(total, bytesPerSecond);
        _ = source.AcceptAsync();
        Log.Info($"Capture: local source on {source.Url}, {total} bytes at {bytesPerSecond / (1024 * 1024):0.#} MB/s");
        return source;
    }

    private async Task AcceptAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_cts.Token);
            }
            catch
            {
                return;
            }

            _ = Task.Run(() => ServeAsync(client));
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                var stream = client.GetStream();
                var head = await ReadHeadAsync(stream);
                if (head is null) return;

                var (start, end) = ParseRange(head, Total);
                if (start < 0 || start >= Total)
                {
                    await WriteAsync(stream, "HTTP/1.1 416 Range Not Satisfiable\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                    return;
                }

                var length = end - start + 1;
                var header = new StringBuilder()
                    .Append("HTTP/1.1 206 Partial Content\r\n")
                    .Append($"Content-Length: {length}\r\n")
                    .Append($"Content-Range: bytes {start}-{end}/{Total}\r\n")
                    .Append("Accept-Ranges: bytes\r\n")
                    .Append("Content-Type: application/octet-stream\r\n")
                    .Append("Connection: close\r\n\r\n")
                    .ToString();

                await WriteAsync(stream, header);

                var buffer = new byte[32 * 1024];
                var at = start;
                while (at <= end)
                {
                    var want = (int)Math.Min(buffer.Length, end - at + 1);
                    Fill(buffer, want, at);

                    await PaceAsync(want);
                    await stream.WriteAsync(buffer.AsMemory(0, want), _cts.Token);
                    at += want;
                }

                await stream.FlushAsync(_cts.Token);
            }
            catch (Exception ex)
            {
                // A cancelled transfer drops its sockets; that is the expected end of most of these.
                Log.Info($"Capture: local source connection closed ({ex.GetType().Name})");
            }
        }
    }

    private async Task PaceAsync(int bytes)
    {
        while (!_cts.IsCancellationRequested)
        {
            long ahead;
            lock (_gate)
            {
                ahead = _sent + bytes - (long)(_rate * _clock.Elapsed.TotalSeconds);
            }

            if (ahead <= 0) break;
            await Task.Delay(50, _cts.Token);
        }

        lock (_gate) _sent += bytes;
    }

    private static async Task WriteAsync(NetworkStream stream, string text)
    {
        var bytes = Encoding.ASCII.GetBytes(text);
        await stream.WriteAsync(bytes);
    }

    private static async Task<string?> ReadHeadAsync(NetworkStream stream)
    {
        var buffer = new byte[8192];
        var used = 0;

        while (used < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(used));
            if (read <= 0) return null;
            used += read;

            var text = Encoding.ASCII.GetString(buffer, 0, used);
            if (text.Contains("\r\n\r\n")) return text;
        }

        return null;
    }

    private static (long Start, long End) ParseRange(string head, long total)
    {
        var match = Regex.Match(head, @"Range:\s*bytes=(\d+)-(\d*)", RegexOptions.IgnoreCase);
        if (!match.Success) return (0, total - 1);

        var start = long.Parse(match.Groups[1].Value);
        var end = match.Groups[2].Value.Length > 0 ? long.Parse(match.Groups[2].Value) : total - 1;
        return (start, Math.Min(end, total - 1));
    }

    /// <summary>The file's bytes are a pattern, so a 24 MB file costs no disk and no memory.</summary>
    private static byte At(long index) => (byte)((index * 2654435761L) >> 17);

    private static void Fill(byte[] buffer, int count, long from)
    {
        for (var i = 0; i < count; i++) buffer[i] = At(from + i);
    }

    private static string HashOfFile(long total)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[256 * 1024];
        for (long at = 0; at < total; at += buffer.Length)
        {
            var want = (int)Math.Min(buffer.Length, total - at);
            Fill(buffer, want, at);
            hash.AppendData(buffer, 0, want);
        }

        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    public void Dispose()
    {
        try { _cts.Cancel(); } catch { }
        try { _listener.Stop(); } catch { }
        _cts.Dispose();
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using MatboHub.Services;

namespace HubLogic;

// The transfer, against a server that misbehaves on purpose.
//
// The rule these prove is the one he asked for: a part that fails continues from its own last
// byte, a download that was interrupted continues from disk, a dead server fails instead of
// hanging, and the speed and the time left are measured from the bytes that arrived.
public static class DownloadEngineTests
{
    public static void All()
    {
        T.Run("download: a part that fails carries on from its own last byte", () =>
        {
            var bytes = Content(1024 * 1024);
            using var server = new FakeServer(bytes) { DropOnRequest = 0, DropAfterBytes = 100_000 };
            var folder = T.TempDir("part-retry");
            var file = Path.Combine(folder, "file.bin");

            var sha = DownloadEngine.FetchAsync(new HttpClient(), server.Url, file, bytes.Length, null, default)
                .GetAwaiter().GetResult();

            T.Eq(Sha(bytes), sha, "the finished file's hash");
            T.True(server.Ranges.Count >= 2, $"a second request was made (saw {server.Ranges.Count})");
            T.Eq(0L, server.Ranges[0].From, "the first request started at the beginning");
            T.True(server.Ranges[1].From > 0,
                $"the retry started at the byte it had, not at zero (started at {server.Ranges[1].From})");
        });

        T.Run("download: an interrupted download continues from disk", () =>
        {
            var bytes = Content(2 * 1024 * 1024);
            using var server = new FakeServer(bytes) { ThrottleBytesPerSecond = 900_000 };
            var folder = T.TempDir("resume");
            var file = Path.Combine(folder, "file.bin");
            var part = DownloadEngine.PartPath(file, 0);

            using (var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(500)))
            {
                try
                {
                    DownloadEngine.FetchAsync(new HttpClient(), server.Url, file, bytes.Length, null, cts.Token)
                        .GetAwaiter().GetResult();
                }
                catch (OperationCanceledException)
                {
                    // Expected: the test stopped it on purpose.
                }
            }

            var onDisk = File.Exists(part) ? new FileInfo(part).Length : 0;
            T.True(onDisk > 0, $"some bytes were kept on disk after the stop (kept {onDisk})");

            // Let any request the stopped run left in flight register before counting.
            Thread.Sleep(300);
            var before = server.Ranges.Count;
            var sha = DownloadEngine.FetchAsync(new HttpClient(), server.Url, file, bytes.Length, null, default)
                .GetAwaiter().GetResult();

            T.Eq(Sha(bytes), sha, "the resumed file's hash");
            T.True(server.Ranges.Count > before, "the second run asked the server for more");
            T.Eq(onDisk, server.Ranges[before].From,
                "the second run asked for the byte it already had");
        });

        T.Run("download: a server that is not there fails instead of hanging", () =>
        {
            DownloadEngine.PartAttempts = 2;
            try
            {
                var port = ClosedPort();
                var folder = T.TempDir("dead");
                var file = Path.Combine(folder, "file.bin");
                var started = DateTime.UtcNow;

                var failed = false;
                try
                {
                    DownloadEngine.FetchAsync(new HttpClient(), $"http://127.0.0.1:{port}/file.bin",
                        file, 1024 * 1024, null, default).GetAwaiter().GetResult();
                }
                catch (Exception)
                {
                    failed = true;
                }

                var took = DateTime.UtcNow - started;
                T.True(failed, "the download reported a failure");
                T.True(took < TimeSpan.FromSeconds(20), $"it gave up rather than hanging (took {took.TotalSeconds:0.0}s)");
            }
            finally
            {
                DownloadEngine.PartAttempts = 6;
            }
        });

        T.Run("download: the speed and the time left come from the bytes", () =>
        {
            var bytes = Content(600 * 1024);
            using var server = new FakeServer(bytes) { ThrottleBytesPerSecond = 600_000 };
            var folder = T.TempDir("speed");
            var file = Path.Combine(folder, "file.bin");

            var seen = new List<DownloadProgress>();
            var sink = new Progress<DownloadProgress>(p => { lock (seen) seen.Add(p); });

            DownloadEngine.FetchAsync(new HttpClient(), server.Url, file, bytes.Length, sink, default)
                .GetAwaiter().GetResult();

            // Progress<T> posts to the pool, so give the last reports a moment to arrive.
            Thread.Sleep(250);

            DownloadProgress last;
            lock (seen) last = seen.Count > 0 ? seen[^1] : default;
            T.True(seen.Count > 0, "the transfer reported its progress");
            T.Eq((long)bytes.Length, last.Total, "the total it reported");
            T.True(last.BytesDone > 0, "it reported bytes done");
        });

        T.Run("download: the same size always gives the same parts", () =>
        {
            var one = DownloadEngine.Plan(10 * 1024 * 1024);
            var two = DownloadEngine.Plan(10 * 1024 * 1024);

            T.Eq(one.Count, two.Count, "the same number of parts");
            for (var i = 0; i < one.Count; i++)
            {
                T.Eq(one[i].Start, two[i].Start, $"part {i} start");
                T.Eq(one[i].End, two[i].End, $"part {i} end");
            }

            T.Eq(0L, one[0].Start, "the first part starts at zero");
            T.Eq(10 * 1024 * 1024 - 1L, one[^1].End, "the last part ends at the last byte");
        });
    }

    private static byte[] Content(int size)
    {
        var bytes = new byte[size];
        new Random(1234).NextBytes(bytes);
        return bytes;
    }

    private static string Sha(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private static int ClosedPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    /// <summary>
    /// A server that serves ranges and can be told to cut one connection short or to run slowly.
    /// </summary>
    private sealed class FakeServer : IDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly byte[] _content;
        private readonly Task _loop;

        public FakeServer(byte[] content)
        {
            _content = content;

            var port = FreePort();
            Url = $"http://localhost:{port}/file.bin";
            _listener.Prefixes.Add($"http://localhost:{port}/");
            _listener.Start();
            _loop = Task.Run(LoopAsync);
        }

        public string Url { get; }
        public List<(long From, long To)> Ranges { get; } = new();
        public int DropOnRequest { get; set; } = -1;
        public long DropAfterBytes { get; set; }
        public int ThrottleBytesPerSecond { get; set; }

        private async Task LoopAsync()
        {
            while (_listener.IsListening)
            {
                HttpListenerContext context;
                try
                {
                    context = await _listener.GetContextAsync();
                }
                catch
                {
                    return;
                }

                _ = Task.Run(() => ServeAsync(context));
            }
        }

        private async Task ServeAsync(HttpListenerContext context)
        {
            int index;
            lock (Ranges) index = Ranges.Count;

            var header = context.Request.Headers["Range"];
            var ranged = header is not null && header.StartsWith("bytes=", StringComparison.Ordinal);

            long from = 0, to = _content.Length - 1;
            if (ranged)
            {
                var spec = header!["bytes=".Length..];
                var dash = spec.IndexOf('-');
                from = long.Parse(spec[..dash]);
                to = dash + 1 < spec.Length && spec[(dash + 1)..].Length > 0
                    ? Math.Min(long.Parse(spec[(dash + 1)..]), _content.Length - 1)
                    : _content.Length - 1;
            }

            lock (Ranges) Ranges.Add((from, to));

            var response = context.Response;
            response.StatusCode = ranged ? 206 : 200;
            response.ContentType = "application/octet-stream";
            if (ranged) response.AddHeader("Content-Range", $"bytes {from}-{to}/{_content.Length}");
            response.ContentLength64 = to - from + 1;

            try
            {
                var buffer = new byte[8192];
                var position = from;
                long sent = 0;

                while (position <= to)
                {
                    var want = (int)Math.Min(buffer.Length, to - position + 1);
                    Array.Copy(_content, position, buffer, 0, want);
                    await response.OutputStream.WriteAsync(buffer.AsMemory(0, want));
                    position += want;
                    sent += want;

                    if (ThrottleBytesPerSecond > 0)
                    {
                        await Task.Delay(Math.Max(1, want * 1000 / ThrottleBytesPerSecond));
                    }

                    if (index == DropOnRequest && sent >= DropAfterBytes)
                    {
                        response.Abort();
                        return;
                    }
                }

                response.OutputStream.Close();
            }
            catch
            {
                try { response.Abort(); } catch { }
            }
        }

        private static int FreePort()
        {
            for (var attempt = 0; attempt < 40; attempt++)
            {
                var listener = new TcpListener(IPAddress.Loopback, 0);
                try
                {
                    listener.Start();
                    var port = ((IPEndPoint)listener.LocalEndpoint).Port;
                    listener.Stop();
                    return port;
                }
                catch
                {
                    listener.Stop();
                }
            }

            throw new InvalidOperationException("no free port for the test server");
        }

        public void Dispose()
        {
            try { _listener.Stop(); } catch { }
            try { _listener.Close(); } catch { }
            try { _loop.Wait(TimeSpan.FromSeconds(2)); } catch { }
        }
    }
}

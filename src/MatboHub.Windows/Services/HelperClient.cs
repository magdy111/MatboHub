using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.IO.Pipes;
using System.Threading;
using System.Threading.Tasks;

namespace MatboHub.Services;

/// <summary>
/// The Hub's side of the helper. Every call is signed, so a helper that is running can tell
/// a request from this user's Hub from anything else that happens to reach the pipe. A null
/// answer means the helper is not there, and the caller falls back to a permission prompt.
/// </summary>
public static class HelperClient
{
    private static readonly object Gate = new();

    /// <summary>
    /// One request per connection, and this side creates the pipe. That is the fix: a pipe
    /// created by this process carries this user's own security and this process's medium
    /// integrity level, and an elevated helper connecting to it is a write-down Windows allows.
    /// Through 0.1.26 the helper created the pipe from its elevated process and this side was
    /// refused with "Access to the path is denied" (Win32 5, no path in the message) six times in
    /// one report, while the helper never served a single request.
    /// </summary>
    public static HelperReply? Send(HelperRequest request, int connectMs)
    {
        // DIAGNOSTIC ONLY, never on main: lets a test run the app with no helper at all, so the
        // installed shape can be compared with and without the elevated second copy.
        if (Environment.GetEnvironmentVariable("MATBOHUB_NO_HELPER") == "1")
        {
            Log.Info("Helper: disabled by MATBOHUB_NO_HELPER, the caller falls back to doing it here");
            return null;
        }

        lock (Gate)
        {
            try
            {
                var key = HelperProtocol.LoadOrCreateKey();

                // A helper is already waiting when it started at logon or has not yet gone idle.
                using (var first = NewServer())
                {
                    if (WaitForHelper(first, connectMs)) return Exchange(first, key, request);
                }

                // Nothing was waiting. Two routes, in this order: the scheduled task, which
                // costs no prompt, and only when that produces nothing, a direct start that
                // lets Windows ask. On this machine the second route has never shown a dialog.
                if (StartViaTask())
                {
                    using var second = NewServer();
                    if (WaitForHelper(second, 6000)) return Exchange(second, key, request);
                    Log.Warn("Helper: the task reported a start but no helper reached the pipe");
                }

                if (!StartDirectly())
                {
                    Log.Warn("Helper: no helper reached the pipe, so this request was not sent");
                    return null;
                }

                using var third = NewServer();
                if (!WaitForHelper(third, 12000))
                {
                    Log.Warn("Helper: a helper was started directly but never reached the pipe");
                    return null;
                }

                return Exchange(third, key, request);
            }
            catch (TimeoutException ex)
            {
                Log.Info($"Helper: it is not running ({HelperProtocol.Describe(ex)})");
                return null;
            }
            catch (IOException ex)
            {
                Log.Warn($"Helper: the pipe failed ({HelperProtocol.Describe(ex)})");
                return null;
            }
            catch (UnauthorizedAccessException ex)
            {
                Log.Warn($"Helper: Windows refused the pipe ({HelperProtocol.Describe(ex)})");
                return null;
            }
            catch (Exception ex)
            {
                Log.Warn($"Helper: the request failed ({HelperProtocol.Describe(ex)})");
                return null;
            }
        }
    }

    private static bool StartViaTask()
    {
        if (!HelperTask.IsRegistered(out var taskExe))
        {
            Log.Warn("Helper: no scheduled task is registered");
            return false;
        }

        if (!HelperTask.Start(out var started))
        {
            Log.Warn($"Helper: the task did not start ({started})");
            return false;
        }

        Log.Info($"Helper: asked the task to start the helper ({started}, task runs '{taskExe}')");
        return true;
    }

    /// <summary>
    /// The second route, used only when the task produced nothing. It asks Windows for the same
    /// elevation the installer already has, and it leaves a helper behind that then points the
    /// task at this build, so the prompt-free route works from the next request on.
    /// </summary>
    private static bool StartDirectly()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
            {
                Log.Warn("Helper: the Hub executable was not found, so the helper cannot be started");
                return false;
            }

            var startInfo = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = "--helper-serve",
                UseShellExecute = true,
                Verb = "runas"
            };

            using var process = Process.Start(startInfo);
            if (process is null)
            {
                Log.Warn("Helper: Windows did not start the helper");
                return false;
            }

            Log.Info($"Helper: started the helper directly (pid {process.Id}); this is the route that asks Windows");
            return true;
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            Log.Warn("Helper: the permission request was declined, so the helper was not started");
            return false;
        }
        catch (Exception ex)
        {
            Log.Warn($"Helper: the helper could not be started directly ({HelperProtocol.Describe(ex)})");
            return false;
        }
    }

    private static NamedPipeServerStream NewServer() =>
        new(HelperProtocol.PipeName,
            PipeDirection.InOut,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous);

    /// <summary>True when a helper arrived before the time ran out.</summary>
    private static bool WaitForHelper(NamedPipeServerStream server, int milliseconds)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(Math.Max(1, milliseconds)));
        try
        {
            server.WaitForConnectionAsync(cts.Token).GetAwaiter().GetResult();
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception ex)
        {
            Log.Warn($"Helper: the pipe could not be opened ({HelperProtocol.Describe(ex)})");
            return false;
        }
    }

    /// <summary>The signed request and its answer, over one connected pipe.</summary>
    private static HelperReply? Exchange(NamedPipeServerStream server, byte[] key, HelperRequest request)
    {
        var body = HelperProtocol.SerializeRequest(request);
        var nonce = Guid.NewGuid().ToString("N");
        var at = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var envelope = new HelperEnvelope
        {
            Body = body,
            Nonce = nonce,
            At = at,
            Sig = HelperProtocol.Sign(key, body, nonce, at)
        };

        HelperProtocol.WriteFrame(server, HelperProtocol.SerializeEnvelope(envelope));

        var replyJson = HelperProtocol.ReadFrame(server);
        return replyJson is null ? null : HelperProtocol.ParseReply(replyJson);
    }

    public static bool Ping(int connectMs = 600)
    {
        var reply = Send(new HelperRequest { Op = "ping" }, connectMs);
        return reply is not null && reply.Ok;
    }

    /// <summary>
    /// Null means the helper never answered and the caller should ask Windows for permission
    /// instead. A reply with Ok=false is an answer: the helper refused, and repeating the
    /// same request elevated would only refuse again.
    /// </summary>
    public static async Task<InstallResult?> InstallAsync(string id, string version, string zipPath, string sha256)
    {
        var request = new HelperRequest
        {
            Op = "install",
            Id = id,
            Version = version,
            ZipPath = zipPath,
            Sha256 = sha256
        };

        HelperReply? reply;
        try
        {
            reply = await Task.Run(() => Send(request, 1500)).WaitAsync(TimeSpan.FromMinutes(10));
        }
        catch (TimeoutException)
        {
            Log.Warn("Helper: the install did not answer within ten minutes");
            return null;
        }

        if (reply is null) return null;

        return new InstallResult
        {
            Ok = reply.Ok,
            Message = reply.Message,
            Folder = reply.Folder,
            ExePath = reply.ExePath
        };
    }

    /// <summary>
    /// Whether the helper that answers right now knows a given op. An older helper sends no
    /// list, so the answer is no and the caller takes the permission-prompt path instead.
    /// </summary>
    public static bool Supports(string op, int connectMs = 800)
    {
        var reply = Send(new HelperRequest { Op = "ping" }, connectMs);
        return reply is not null && reply.Ok && reply.Ops is not null &&
               reply.Ops.Any(x => string.Equals(x, op, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Null means nothing answered; a reply with Ok=false is the helper's answer.</summary>
    /// <summary>
    /// Asks the helper to write a Start menu entry. The Hub never writes one itself: doing that
    /// while its own window is up is what killed it, so a helper that cannot be reached means no
    /// entry now, and the one at the next start fixes it.
    /// </summary>
    public static bool Shortcut(string id, string name, string exePath, int connectMs = 5000)
    {
        var reply = Send(new HelperRequest { Op = "shortcut", Id = id, Name = name, ExePath = exePath }, connectMs);
        var ok = reply?.Ok == true;
        if (!ok) Log.Warn($"Shortcut: the helper did not write the entry for '{id}' ({reply?.Message ?? "no answer"})");
        return ok;
    }

    public static HelperReply? Uninstall(string id, int connectMs = 5000)
    {
        return Send(new HelperRequest { Op = "uninstall", Id = id }, connectMs);
    }

    public static bool TryPrune(string id, string keepVersion, string keepWhilePending)
    {
        var reply = Send(new HelperRequest
        {
            Op = "prune",
            Id = id,
            KeepVersion = keepVersion,
            KeepWhilePending = keepWhilePending
        }, 800);

        return reply is not null && reply.Ok;
    }
}

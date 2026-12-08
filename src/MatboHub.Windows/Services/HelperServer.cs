using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text.RegularExpressions;
using System.Threading;

namespace MatboHub.Services;

/// <summary>
/// The elevated side. It runs from the scheduled task with no window and does the things that
/// need administrator rights: writing a version folder under Program Files, pruning old ones,
/// removing an app. It verifies a signature before it reads a request, and it re-checks the
/// download's hash itself.
///
/// The pipe belongs to the Hub, not to this side. Through 0.1.26 this process created it and the
/// unelevated Hub was refused with Win32 5 on every attempt while never getting a single request
/// through; a pipe created from an elevated process is exactly what a medium-integrity client
/// cannot open. Connecting to the Hub's pipe instead is a write-down, which Windows allows.
/// </summary>
public static class HelperServer
{
    private static readonly HashSet<string> Seen = new(StringComparer.Ordinal);
    private static readonly object SeenLock = new();
    private static bool _exitRequested;

    private static readonly Regex IdPattern = new("^[a-z0-9][a-z0-9-]{0,40}$", RegexOptions.Compiled);
    private static readonly Regex VersionPattern = new("^[0-9A-Za-z][0-9A-Za-z.+_-]{0,31}$", RegexOptions.Compiled);

    public static int Run(int idleMinutes)
    {
        Log.Info($"Helper: starting {(HelperTask.IsElevated() ? "elevated" : "not elevated")}, session {SessionId()}, idle exit after {idleMinutes} minutes");

        var key = HelperProtocol.LoadKey();
        if (key is null)
        {
            // No key means the Hub has never run here, and nothing could be verified.
            Log.Warn("Helper: no key yet, so there is nothing to verify against. Starting the Hub once fixes this.");
            return 3;
        }

        PointTaskHere();
        RepairShortcut();

        var idle = TimeSpan.FromMinutes(Math.Max(1, idleMinutes));
        var deadline = DateTimeOffset.UtcNow.Add(idle);

        while (true)
        {
            using var pipe = WaitForHub(deadline);
            if (pipe is null)
            {
                Log.Info("Helper: nothing to do for a while, exiting until it is needed again");
                return 0;
            }

            try
            {
                var json = HelperProtocol.ReadFrame(pipe);
                if (json is not null)
                {
                    var reply = Handle(key, json);
                    HelperProtocol.WriteFrame(pipe, HelperProtocol.SerializeReply(reply));
                    pipe.WaitForPipeDrain();
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"Helper: the request failed ({HelperProtocol.Describe(ex)})");
            }

            if (_exitRequested)
            {
                Log.Info("Helper: exiting so the new version can take over");
                return 0;
            }
        }
    }

    /// <summary>
    /// True when the Hub's own window is up. The copy that owns the Hub creates the named event
    /// that a second launch uses to raise it; the helper never creates it. A helper started from
    /// the task at logon sees nothing here and repairs the entry, and a helper started by the Hub
    /// sees the event and leaves the entry alone until the next start.
    /// </summary>
    private static bool HubIsRunning()
    {
        try
        {
            if (EventWaitHandle.TryOpenExisting(SingleInstance.EventName, out var handle))
            {
                using (handle)
                {
                }

                return true;
            }
        }
        catch (Exception ex)
        {
            // If this cannot be answered, the entry is left alone: writing it is what killed the
            // Hub, and a Start menu entry a day out of date is the smaller problem.
            Log.Warn($"Helper: could not tell whether the Hub is running ({HelperProtocol.Describe(ex)})");
            return true;
        }

        return false;
    }

    /// <summary>
    /// Puts the Start menu entry back on the version that is actually installed, from here rather
    /// than from the Hub's own launch.
    ///
    /// The entry belongs in the per-user Start menu, and this process is the same exe, in the same
    /// install folder, running as the same user: it can write the entry just as well as the Hub can.
    /// What it does not have is a XAML window starting up at the same moment, which is where the
    /// Hub was dying. Doing it here also means the entry is repaired at logon, when the task starts
    /// and the Hub may not be running at all.
    /// </summary>
    private static void RepairShortcut()
    {
        if (Environment.GetEnvironmentVariable("MATBOHUB_NO_SHORTCUT") == "1")
        {
            Log.Info("Helper: shortcut repair skipped by MATBOHUB_NO_SHORTCUT");
            return;
        }

        // Never write the entry while the Hub's own window is running. Every run that died did
        // so a second or two after this write, with the window already up, and the runs where
        // the entry was not written did not die at all. The entry is not urgent: it is repaired
        // here at logon, or by the next install or update, both of which happen with no Hub open.
        if (HubIsRunning())
        {
            Log.Info("Helper: the Hub is running, so the Start menu entry is left for the next start");
            return;
        }

        try
        {
            ShortcutService.Ensure();
        }
        catch (Exception ex)
        {
            Log.Warn($"Helper: the shortcut could not be repaired ({HelperProtocol.Describe(ex)})");
        }
    }

    /// <summary>
    /// If the task still runs another build - an older folder, or one that was pruned - point it
    /// at this exe now. This process is already elevated, so it costs nothing, and it means one
    /// successful start fixes every start after it, including one that had to be started
    /// directly because the task produced nothing.
    /// </summary>
    private static void PointTaskHere()
    {
        try
        {
            var mine = Environment.ProcessPath ?? "";
            if (string.IsNullOrEmpty(mine)) return;
            if (!HelperTask.IsRegistered(out var registered)) return;
            if (string.IsNullOrEmpty(registered)) return;

            var same = string.Equals(
                Path.GetFullPath(registered).TrimEnd(Path.DirectorySeparatorChar),
                Path.GetFullPath(mine).TrimEnd(Path.DirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase);

            if (same) return;

            Log.Info($"Helper: the task runs '{registered}' and this is '{mine}', pointing the task here");
            var ok = HelperTask.Register(mine, out var message);
            Log.Info($"Helper: task re-registered ok={ok} {message}");
        }
        catch (Exception ex)
        {
            Log.Warn($"Helper: the task could not be checked ({HelperProtocol.Describe(ex)})");
        }
    }

    /// <summary>
    /// Waits for the Hub to open its pipe. A helper started at logon usually waits here a long
    /// time, which is why the idle deadline is the only thing that ends it.
    /// </summary>
    private static NamedPipeClientStream? WaitForHub(DateTimeOffset deadline)
    {
        var attempts = 0;
        while (DateTimeOffset.UtcNow < deadline)
        {
            var candidate = new NamedPipeClientStream(
                ".",
                HelperProtocol.PipeName,
                PipeDirection.InOut,
                PipeOptions.Asynchronous);

            try
            {
                candidate.Connect(500);
                Log.Info("Helper: connected to the Hub");
                return candidate;
            }
            catch (TimeoutException)
            {
                // Nothing is waiting for us yet. That is the normal state at logon.
                candidate.Dispose();
                Thread.Sleep(250);
            }
            catch (Exception ex)
            {
                candidate.Dispose();
                attempts++;

                // Once, then every ten tries: a pipe that keeps refusing is the thing worth
                // reading in the report, and a line every half second is not.
                if (attempts <= 3 || attempts % 10 == 0)
                {
                    Log.Warn($"Helper: could not reach the Hub's pipe ({HelperProtocol.Describe(ex)})");
                }

                Thread.Sleep(500);
            }
        }

        return null;
    }

    private static int SessionId()
    {
        try
        {
            return Process.GetCurrentProcess().SessionId;
        }
        catch (Exception)
        {
            return -1;
        }
    }

    private static HelperReply Handle(byte[] key, string json)
    {
        var envelope = HelperProtocol.ParseEnvelope(json);
        if (envelope is null) return Refuse("The request could not be read");

        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (Math.Abs(now - envelope.At) > HelperProtocol.MaxSkewSeconds * 1000L)
        {
            Log.Warn("Helper: refused a request whose timestamp is outside the window");
            return Refuse("The request is out of date");
        }

        lock (SeenLock)
        {
            if (!Seen.Add(envelope.Nonce))
            {
                Log.Warn("Helper: refused a request that was already used");
                return Refuse("The request was already used");
            }

            if (Seen.Count > 2000) Seen.Clear();
        }

        if (!HelperProtocol.Verify(key, envelope))
        {
            Log.Warn("Helper: refused a request that was not signed with this user's key");
            return Refuse("The request was not signed by this Hub");
        }

        var request = HelperProtocol.ParseRequest(envelope.Body);
        if (request is null) return Refuse("The request body could not be read");

        // One line per served request: this is the proof in the report that the helper is
        // actually doing the work, and which op it did, without reading anything else.
        Log.Info($"Helper: serving '{request.Op}'");

        return request.Op switch
        {
            "ping" => new HelperReply
            {
                Ok = true,
                Message = "ready",
                Ops = new List<string>(HelperProtocol.SupportedOps)
            },
            "install" => Install(request),
            "prune" => Prune(request),
            "register-task" => RegisterTask(request),
            "uninstall" => RemoveApp(request.Id ?? ""),
            "shortcut" => WriteShortcut(request),
            _ => Refuse($"Unknown request '{request.Op}'")
        };
    }

    private static HelperReply Install(HelperRequest request)
    {
        if (!IdPattern.IsMatch(request.Id ?? "")) return Refuse("That app id is not allowed");
        if (!VersionPattern.IsMatch(request.Version ?? "")) return Refuse("That version is not allowed");
        if (string.IsNullOrEmpty(request.Sha256)) return Refuse("No checksum was given");

        // Only a file inside the Hub's own data folder, so the elevated side can never be
        // pointed at a zip somewhere else on the disk.
        var dataRoot = Path.GetFullPath(Log.DataDirectory).TrimEnd(Path.DirectorySeparatorChar);
        string full;
        try
        {
            full = Path.GetFullPath(request.ZipPath ?? "");
        }
        catch (Exception)
        {
            return Refuse("That file path is not valid");
        }

        if (!full.StartsWith(dataRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            return Refuse("The file to install must be inside the Hub's own folder");
        }

        Log.Info($"Helper: installing {request.Id} {request.Version}");
        var result = InstallService.ExecuteCore(request.Id, request.Version, full, request.Sha256);

        if (result.Ok && string.Equals(request.Id, "matbo-hub", StringComparison.OrdinalIgnoreCase))
        {
            // The task runs this exe, and this exe lives in the folder that is now the
            // previous version. Point the task at the new one, then step out of the way.
            if (HelperTask.Register(result.ExePath, out var message))
            {
                Log.Info($"Helper: the task now runs {result.ExePath}");
            }
            else
            {
                Log.Warn($"Helper: the task could not be pointed at the new version ({message})");
            }

            _exitRequested = true;
        }

        return new HelperReply
        {
            Ok = result.Ok,
            Message = result.Message,
            Folder = result.Folder,
            ExePath = result.ExePath
        };
    }

    private static HelperReply Prune(HelperRequest request)
    {
        if (!IdPattern.IsMatch(request.Id ?? "")) return Refuse("That app id is not allowed");
        if (!VersionPattern.IsMatch(request.KeepVersion ?? "")) return Refuse("That version is not allowed");

        // Never delete the folder this helper is running from: Windows would refuse anyway,
        // but a half-deleted folder is worse than one left alone for the next start.
        var keep = request.KeepWhilePending ?? "";
        if (string.Equals(request.Id, "matbo-hub", StringComparison.OrdinalIgnoreCase))
        {
            var mine = InstallService.RunningVersion(request.Id);
            if (!string.IsNullOrEmpty(mine)) keep = mine;
        }

        Log.Info($"Helper: pruning {request.Id}, keeping {request.KeepVersion} and '{keep}'");
        InstallService.PruneOtherVersions(request.Id, request.KeepVersion, keep);
        return new HelperReply { Ok = true, Message = "Pruned" };
    }

    /// <summary>
    /// Deletes one app's folder under Program Files. The Hub sends an id and nothing else, so
    /// there is no path here to get wrong: the folder is rebuilt from the id and then checked
    /// against the shape it must have before anything is touched. Everything outside Program
    /// Files - the registry entry, the Start menu entry, the Hub's own records, the app's data
    /// folder - belongs to the unelevated Hub, which is the only side that can touch the
    /// signed-in user's profile safely.
    /// </summary>
    public static HelperReply RemoveApp(string id)
    {
        if (!IdPattern.IsMatch(id ?? "")) return Refuse("That app id is not allowed");
        if (string.Equals(id, "matbo-hub", StringComparison.OrdinalIgnoreCase))
        {
            return Refuse("The Hub cannot remove itself");
        }

        try
        {
            var apps = Path.GetFullPath(Path.Combine(InstallService.InstallRoot, "apps"))
                .TrimEnd(Path.DirectorySeparatorChar);
            var target = Path.GetFullPath(InstallService.AppRoot(id)).TrimEnd(Path.DirectorySeparatorChar);

            // Exactly one level under "apps", and nothing that is "apps" itself.
            var parent = Path.GetDirectoryName(target);
            if (string.IsNullOrEmpty(parent) || !string.Equals(parent, apps, StringComparison.OrdinalIgnoreCase))
            {
                Log.Warn($"Helper: refused to remove '{target}', it is not an app folder");
                return Refuse("That is not an app folder");
            }

            if (!Directory.Exists(target))
            {
                Log.Info($"Helper: {target} is already gone");
                return new HelperReply { Ok = true, Message = "Already removed" };
            }

            Directory.Delete(target, true);
            Log.Info($"Helper: removed {target}");
            return new HelperReply { Ok = true, Message = "Removed", Folder = target };
        }
        catch (Exception ex)
        {
            Log.Warn($"Helper: the app folder could not be removed ({ex.Message})");
            return new HelperReply { Ok = false, Message = $"Could not remove the app folder: {ex.Message}" };
        }
    }

    private static HelperReply RegisterTask(HelperRequest request)
    {
        var exe = string.IsNullOrEmpty(request.ExePath) ? Environment.ProcessPath ?? "" : request.ExePath;
        if (!File.Exists(exe)) return Refuse("That exe is not on disk");

        var ok = HelperTask.Register(exe, out var message);
        return new HelperReply { Ok = ok, Message = message };
    }

    /// <summary>
    /// Writes a Start menu entry from here, never from the Hub's own process.
    ///
    /// Writing one of these while the Hub is running is what killed it: every crash we could
    /// reproduce followed the write by a second or two. The entry is the same either way, and
    /// this process has no window starting up beside it.
    /// </summary>
    private static HelperReply WriteShortcut(HelperRequest request)
    {
        var exe = request.ExePath ?? "";
        if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
        {
            return Refuse($"there is no exe to point an entry at: '{exe}'");
        }

        if (string.Equals(request.Id, "matbo-hub", StringComparison.OrdinalIgnoreCase))
        {
            ShortcutService.PointAt(exe);
        }
        else
        {
            ShortcutService.EnsureApp(request.Name ?? "", exe);
        }

        return new HelperReply { Ok = true, Message = "entry written", ExePath = exe };
    }

    private static HelperReply Refuse(string message)
    {
        Log.Warn($"Helper: refused. {message}");
        return new HelperReply { Ok = false, Message = message };
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace VideoAssets.Services;

/// <summary>What one drop did, counted so the status line can say it in one sentence.</summary>
public sealed class DropResult
{
    /// <summary>The scene the files landed in. A dropped folder named a new scene, so this can
    /// differ from the name that was asked for.</summary>
    public string Scene { get; set; } = "";

    public string SceneFolder { get; set; } = "";

    /// <summary>Files that were written into the scene, second copies included.</summary>
    public int Copied { get; set; }

    /// <summary>Of those, the ones whose name was taken and that landed as "name (2)".</summary>
    public int SecondCopy { get; set; }

    /// <summary>The same name and the same size was already in the scene, so it was left alone.</summary>
    public int AlreadyThere { get; set; }

    /// <summary>Not a picture or a clip, so it was not copied: the app would not index it.</summary>
    public int NotMedia { get; set; }

    public int Failed { get; set; }

    /// <summary>Full paths of everything that was copied, for the index.</summary>
    public List<string> Added { get; } = new();

    public bool NewScene { get; set; }

    public int Total => Copied + AlreadyThere + NotMedia + Failed;
}

/// <summary>How far a drop has got, for the status line.</summary>
public sealed class DropProgress
{
    public int Done { get; set; }
    public int Total { get; set; }
    public string Name { get; set; } = "";
}

/// <summary>
/// Puts what he drops into the project folder. This is the one place the app writes inside
/// his folder, and it only ever adds: a file is copied to a new name, nothing is renamed,
/// moved or deleted, and a name that is already taken is never written over.
///
/// A copy goes to "name.ext.copying" first and is renamed into place only when it is whole,
/// so a copy that was interrupted never sits in the scene looking like a finished file. The
/// index ignores that extension, so a leftover is invisible to the app.
/// </summary>
public static class DropService
{
    private const int Buffer = 1024 * 1024;
    private const string Partial = ".copying";
    private const int MaxDepth = 12;

    /// <summary>The name a new scene gets: the folder's own name, the file's name without its
    /// extension, or a plain "New scene" when several things were dropped at once.</summary>
    public const string NewSceneName = "New scene";

    public static string SceneNameFor(IReadOnlyList<string> paths)
    {
        if (paths.Count == 1)
        {
            var one = paths[0];
            try
            {
                if (Directory.Exists(one)) return SafeFolderName(Path.GetFileName(one.TrimEnd('\\', '/')));
                if (File.Exists(one)) return SafeFolderName(Path.GetFileNameWithoutExtension(one));
            }
            catch (Exception ex)
            {
                Log.Warn($"Drop: the dropped name could not be read ({ex.Message})");
            }
        }

        return NewSceneName;
    }

    /// <summary>
    /// Copies what was dropped into the scene's folder. A dropped folder gives its contents to
    /// the scene rather than a folder inside it, so dropping "Scene 4" makes a scene of its
    /// pictures, not a scene holding one folder.
    /// </summary>
    public static async Task<DropResult> CopyAsync(string projectFolder, string scene,
        IReadOnlyList<string> paths, IProgress<DropProgress>? progress, CancellationToken token)
    {
        var result = new DropResult { Scene = scene };

        if (string.IsNullOrWhiteSpace(projectFolder) || !Directory.Exists(projectFolder))
        {
            result.Failed = paths.Count;
            Log.Warn($"Drop: {projectFolder} is not there, nothing was copied");
            return result;
        }

        try
        {
            // Loose files live in the project folder itself; every other scene is a folder in it.
            var target = scene == "Unsorted"
                ? projectFolder
                : Path.Combine(projectFolder, SafeFolderName(scene));

            // A second drop of several things at once gets its own scene instead of joining the
            // first "New scene" and mixing two unrelated batches.
            if (scene == NewSceneName)
            {
                var n = 1;
                while (Directory.Exists(target))
                {
                    n++;
                    target = Path.Combine(projectFolder, NewSceneName + " " + n);
                }
                result.NewScene = true;
                result.Scene = Path.GetFileName(target);
            }

            Directory.CreateDirectory(target);
            result.SceneFolder = target;

            var plan = Plan(paths, token);
            var total = plan.Count;
            var done = 0;

            foreach (var (source, relative) in plan)
            {
                token.ThrowIfCancellationRequested();
                done++;
                progress?.Report(new DropProgress { Done = done, Total = total, Name = Path.GetFileName(source) });

                if (!IndexService.IsMedia(source))
                {
                    result.NotMedia++;
                    continue;
                }

                var landed = await PlaceAsync(source, target, relative, result, token).ConfigureAwait(false);
                if (landed is not null) result.Added.Add(landed);
            }

            Log.Info($"Drop: {result.Scene} got {result.Copied} files ({result.SecondCopy} as a second copy, " +
                     $"{result.AlreadyThere} already there, {result.NotMedia} not media, {result.Failed} failed)");
        }
        catch (OperationCanceledException)
        {
            Log.Info("Drop: the copy was cancelled");
            throw;
        }
        catch (Exception ex)
        {
            result.Failed++;
            Log.Error("Drop: the copy could not be made", ex);
        }

        return result;
    }

    /// <summary>Every file the drop brings, with where it goes inside the scene folder.</summary>
    private static List<(string Source, string Relative)> Plan(IReadOnlyList<string> paths, CancellationToken token)
    {
        var plan = new List<(string Source, string Relative)>();

        foreach (var path in paths)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                if (Directory.Exists(path))
                {
                    Walk(path, "", 0, plan, token);
                }
                else if (File.Exists(path))
                {
                    plan.Add((path, Path.GetFileName(path)));
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                Log.Warn($"Drop: {path} could not be read ({ex.Message})");
            }
        }

        return plan;
    }

    private static void Walk(string folder, string inside, int depth, List<(string, string)> plan, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();

        string[] files;
        try
        {
            files = Directory.GetFiles(folder);
        }
        catch (Exception ex)
        {
            Log.Warn($"Drop: {folder} could not be listed ({ex.Message})");
            return;
        }

        Array.Sort(files, StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            if (file.EndsWith(Partial, StringComparison.OrdinalIgnoreCase)) continue;
            plan.Add((file, Path.Combine(inside, Path.GetFileName(file))));
        }

        if (depth >= MaxDepth) return;

        string[] subs;
        try
        {
            subs = Directory.GetDirectories(folder);
        }
        catch (Exception ex)
        {
            Log.Warn($"Drop: {folder} could not be listed ({ex.Message})");
            return;
        }

        Array.Sort(subs, StringComparer.OrdinalIgnoreCase);
        foreach (var sub in subs)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                // A link is not followed: a junction pointing at its own parent would not end.
                if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) != 0) continue;
            }
            catch (Exception)
            {
                continue;
            }

            Walk(sub, Path.Combine(inside, Path.GetFileName(sub)), depth + 1, plan, token);
        }
    }

    /// <summary>
    /// One file into the scene. The plain name is used when it is free; when it is taken the
    /// file goes beside it as "name (2)", and when the name is taken by the very same file -
    /// the same size, dropped twice - it is left where it is instead of being copied again.
    /// Returns the path it landed at, or null when nothing was written.
    /// </summary>
    private static async Task<string?> PlaceAsync(string source, string sceneFolder, string relative,
        DropResult result, CancellationToken token)
    {
        var wanted = Path.Combine(sceneFolder, relative);
        var folder = Path.GetDirectoryName(wanted) ?? sceneFolder;
        Directory.CreateDirectory(folder);

        var name = Path.GetFileName(wanted);
        var stem = Path.GetFileNameWithoutExtension(name);
        var ext = Path.GetExtension(name);

        var target = wanted;
        var copies = 0;
        while (File.Exists(target))
        {
            if (copies == 0 && SameSize(source, target))
            {
                result.AlreadyThere++;
                return null;
            }

            copies++;
            target = Path.Combine(folder, stem + " (" + (copies + 1) + ")" + ext);
        }

        var partial = target + Partial;
        try
        {
            TryDelete(partial);

            await using (var from = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read,
                             Buffer, FileOptions.Asynchronous | FileOptions.SequentialScan))
            await using (var to = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None,
                             Buffer, FileOptions.Asynchronous))
            {
                await from.CopyToAsync(to, Buffer, token).ConfigureAwait(false);
                await to.FlushAsync(token).ConfigureAwait(false);
            }

            // The name is only claimed once the bytes are all there.
            File.Move(partial, target);

            try
            {
                File.SetLastWriteTimeUtc(target, File.GetLastWriteTimeUtc(source));
            }
            catch (Exception ex)
            {
                Log.Warn($"Drop: the time of {name} could not be kept ({ex.Message})");
            }

            result.Copied++;
            if (copies > 0) result.SecondCopy++;
            Log.Info($"Drop: {name} copied to {Path.GetFileName(target)}");
            return target;
        }
        catch (OperationCanceledException)
        {
            TryDelete(partial);
            throw;
        }
        catch (Exception ex)
        {
            TryDelete(partial);
            result.Failed++;
            Log.Warn($"Drop: {name} could not be copied ({ex.Message})");
            return null;
        }
    }

    private static bool SameSize(string source, string target)
    {
        try
        {
            return new FileInfo(source).Length == new FileInfo(target).Length;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex)
        {
            Log.Warn($"Drop: {Path.GetFileName(path)} could not be cleaned up ({ex.Message})");
        }
    }

    /// <summary>
    /// A scene name is a folder name, so it has to be one Windows accepts: no reserved
    /// characters, no trailing dot, not a device name.
    /// </summary>
    public static string SafeFolderName(string name)
    {
        var trimmed = (name ?? "").Trim();
        if (trimmed.Length == 0) return NewSceneName;

        var bad = Path.GetInvalidFileNameChars();
        var text = new System.Text.StringBuilder(trimmed.Length);
        foreach (var ch in trimmed) text.Append(Array.IndexOf(bad, ch) >= 0 ? '-' : ch);

        var safe = text.ToString().Trim().TrimEnd('.');
        if (safe.Length == 0) return NewSceneName;

        foreach (var reserved in new[] { "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "LPT1", "LPT2", "LPT3" })
        {
            if (string.Equals(reserved, safe, StringComparison.OrdinalIgnoreCase)) safe = "_" + safe;
        }

        return safe.Length > 120 ? safe[..120].TrimEnd('.', ' ') : safe;
    }
}

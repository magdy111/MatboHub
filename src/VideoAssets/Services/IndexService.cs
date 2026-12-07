using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using VideoAssets.Models;

namespace VideoAssets.Services;

/// <summary>
/// Reads a project folder and remembers it. Read-only over his files: every file is opened
/// to be listed and, later, to be read for a thumbnail. Nothing in the folder is renamed,
/// moved, written or deleted, and the index never goes inside it.
/// </summary>
public static class IndexService
{
    private static readonly string[] Stills =
    {
        ".jpg", ".jpeg", ".png", ".tif", ".tiff", ".webp", ".bmp", ".heic", ".heif",
        ".dng", ".arw", ".cr2", ".cr3", ".nef", ".raf", ".orf", ".rw2", ".srw"
    };

    private static readonly string[] Videos =
    {
        ".mp4", ".mov", ".m4v", ".avi", ".mkv", ".mts", ".m2ts", ".wmv", ".webm", ".mxf"
    };

    public static string ProjectsDirectory => Path.Combine(Log.DataDirectory, "projects");

    public static string FileFor(string id) => Path.Combine(ProjectsDirectory, id + ".json");

    /// <summary>A folder gets one stable id, so the same folder is never indexed twice.</summary>
    public static string IdFor(string folder)
    {
        var normal = Path.GetFullPath(folder).TrimEnd('\\', '/').ToLowerInvariant();
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(normal));
        return Convert.ToHexString(hash, 0, 8).ToLowerInvariant();
    }

    /// <summary>True when this is a file the app would index: a still or a clip it knows.
    /// A drop uses this so it never copies something the grid would then hide.</summary>
    public static bool IsMedia(string file)
    {
        var ext = Path.GetExtension(file).ToLowerInvariant();
        return Videos.Contains(ext) || Stills.Contains(ext);
    }

    /// <summary>
    /// Files that just landed in the project, straight into the index. A drop of three
    /// pictures should not cost a walk of the whole folder, and the scene it went into has to
    /// show them the moment they are there.
    /// </summary>
    public static void Added(ProjectIndex index, IReadOnlyList<string> files)
    {
        var added = 0;

        foreach (var file in files)
        {
            try
            {
                var relative = Path.GetRelativePath(index.Folder, file).Replace('\\', '/');
                if (relative.StartsWith("..", StringComparison.Ordinal)) continue;

                var known = index.Items.FirstOrDefault(i => string.Equals(i.Relative, relative, StringComparison.OrdinalIgnoreCase));
                if (known is not null)
                {
                    known.Path = file;
                    continue;
                }

                var ext = Path.GetExtension(file).ToLowerInvariant();
                var scene = relative.Contains('/') ? relative[..relative.IndexOf('/')] : "Unsorted";

                index.Items.Add(new MediaItem
                {
                    Relative = relative,
                    Path = file,
                    Name = Path.GetFileName(file),
                    Scene = scene,
                    IsVideo = Videos.Contains(ext),
                    Bytes = SafeLength(file),
                    ShotKey = ShotKeyOf(file)
                });

                index.Scene(scene);
                added++;
            }
            catch (Exception ex)
            {
                Log.Warn($"Index: {Path.GetFileName(file)} could not be added ({ex.Message})");
            }
        }

        if (added == 0) return;

        index.Items.Sort(BySceneThenShot);
        index.RecomputeVariants();
        index.UpdatedAt = DateTimeOffset.Now;
        Save(index);
        Log.Info($"Index: {added} files added, {index.Items.Count} in all");
    }

    /// <summary>The order the grid reads in: scene, then shot, then name.</summary>
    private static int BySceneThenShot(MediaItem a, MediaItem b)
    {
        var byScene = string.Compare(a.Scene, b.Scene, StringComparison.OrdinalIgnoreCase);
        if (byScene != 0) return byScene;

        var byShot = string.Compare(a.ShotKey, b.ShotKey, StringComparison.OrdinalIgnoreCase);
        return byShot != 0 ? byShot : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Points a project at the same folder at a new path - renamed or moved outside the app.
    /// The id and the index stay, so notes, scripts and favourites survive; only the root and
    /// every item's full path change.
    /// </summary>
    public static ProjectIndex Relink(ProjectIndex index, string folder)
    {
        index.Folder = folder;
        foreach (var item in index.Items)
        {
            item.Path = Path.Combine(folder, item.Relative.Replace('/', '\\'));
        }

        index.RecomputeVariants();
        return index;
    }

    public static ProjectIndex? Load(string id)
    {
        try
        {
            var file = FileFor(id);
            if (!File.Exists(file)) return null;

            var json = File.ReadAllText(file);
            var index = JsonSerializer.Deserialize<ProjectIndex>(json);
            if (index is null) return null;

            foreach (var item in index.Items)
            {
                item.Path = Path.Combine(index.Folder, item.Relative.Replace('/', '\\'));
            }

            index.RecomputeVariants();
            return index;
        }
        catch (Exception ex)
        {
            Log.Error("Index: the project could not be read", ex);
            return null;
        }
    }

    // One save at a time. The scan thread, the debounce timer and the settings page all
    // reach this, and two saves writing the same file at once would leave one of them
    // half-written.
    private static readonly object SaveGate = new();

    /// <summary>
    /// Writes the index in one move. The new text goes to a temp file and is flushed to
    /// the disk, and only then does it replace the old index in a single rename. A crash
    /// at any moment leaves either the previous index or the new one on disk, never
    /// nothing.
    /// </summary>
    public static void Save(ProjectIndex index)
    {
        lock (SaveGate)
        {
            try
            {
                Directory.CreateDirectory(ProjectsDirectory);
                index.RememberMarks();
                index.UpdatedAt = DateTimeOffset.Now;
                var json = JsonSerializer.Serialize(index, new JsonSerializerOptions { WriteIndented = true });
                var file = FileFor(index.Id);
                var temp = file + ".tmp";
                var bytes = new UTF8Encoding(false).GetBytes(json);

                using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None,
                           4096, FileOptions.WriteThrough))
                {
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }

                // A single rename over the old file: it is never deleted first, so there is
                // no moment when the project has no index at all.
                File.Move(temp, file, overwrite: true);
            }
            catch (Exception ex)
            {
                Log.Error("Index: the project could not be saved", ex);
            }
        }
    }

    /// <summary>
    /// The walk. Runs off the UI thread and reports batches, so a folder with tens of
    /// thousands of files fills in as it goes instead of holding the window still.
    /// </summary>
    /// <summary>The folders the last walk could not list, for the status line.</summary>
    public static IReadOnlyList<string> LastUnreadable { get; private set; } = Array.Empty<string>();

    public static Task<ProjectIndex> ScanAsync(ProjectIndex index, Action<ProjectIndex, int> progress,
        CancellationToken token)
    {
        return Task.Run(() =>
        {
            var folder = index.Folder;
            var known = index.Items
                .GroupBy(i => i.Relative)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            var notes = index.Scenes.ToDictionary(s => s.Key, s => s, StringComparer.OrdinalIgnoreCase);

            var items = new List<MediaItem>();
            var scenes = new List<SceneEntry>();
            var nextReport = 200;
            var count = 0;
            // Folders that could not be listed on this pass. They are not folders whose files
            // were deleted, so the index keeps what it had there and the window says so.
            var unreadable = new List<string>();

            void Take(string scene, string file)
            {
                token.ThrowIfCancellationRequested();

                var ext = Path.GetExtension(file).ToLowerInvariant();
                var isVideo = Videos.Contains(ext);
                if (!isVideo && !Stills.Contains(ext)) return;

                var relative = Path.GetRelativePath(folder, file).Replace('\\', '/');
                known.TryGetValue(relative, out var before);
                // A file that was out of sight for a scan - its folder renamed away, a drive
                // asleep - comes back with the marks it had.
                index.Marks.TryGetValue(relative, out var mark);

                var item = new MediaItem
                {
                    Relative = relative,
                    Path = file,
                    Name = Path.GetFileName(file),
                    Scene = scene,
                    IsVideo = isVideo,
                    Bytes = SafeLength(file),
                    ShotKey = ShotKeyOf(file),
                    Favourite = before?.Favourite ?? mark?.Favourite ?? false,
                    Used = before?.Used ?? mark?.Used ?? false,
                    Duration = before?.Duration ?? 0
                };

                items.Add(item);
                count++;

                // What has been read so far goes onto the project, so the grid fills in while
                // the walk is still going instead of appearing all at once. Each of these copies
                // the whole list and makes the page rebuild its grid, so on a folder of a
                // hundred thousand files the gap grows with the walk instead of staying at 200.
                if (count >= nextReport)
                {
                    index.Items = items.ToList();
                    progress(index, count);
                    nextReport = count + Math.Max(200, count / 10);
                }
            }

            void TakeScene(string scene, string directory)
            {
                IEnumerable<string> files;
                try
                {
                    files = Directory.EnumerateFiles(directory);
                }
                catch (Exception ex)
                {
                    Log.Warn($"Index: {directory} could not be listed ({ex.Message})");
                    unreadable.Add(directory);
                    return;
                }

                foreach (var file in files) Take(scene, file);
            }

            // A scene is a top-level subfolder, and everything under it belongs to that
            // scene however deep it sits. A folder that is a link is not followed, so a
            // junction pointing at its own parent cannot walk forever.
            void TakeTree(string scene, string directory, int depth)
            {
                TakeScene(scene, directory);
                if (depth >= 12) return;

                string[] subs;
                try
                {
                    subs = Directory.GetDirectories(directory);
                }
                catch (Exception ex)
                {
                    Log.Warn($"Index: {directory} could not be listed ({ex.Message})");
                    unreadable.Add(directory);
                    return;
                }

                Array.Sort(subs, StringComparer.OrdinalIgnoreCase);
                foreach (var sub in subs)
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) != 0) continue;
                    }
                    catch (Exception)
                    {
                        continue;
                    }
                    TakeTree(scene, sub, depth + 1);
                }
            }

            // Files sitting loose in the project folder are kept together as Unsorted
            // rather than being dropped.
            TakeScene("Unsorted", folder);

            string[] directories;
            try
            {
                directories = Directory.GetDirectories(folder);
            }
            catch (Exception ex)
            {
                Log.Warn($"Index: the folder could not be listed ({ex.Message})");
                unreadable.Add(folder);
                directories = Array.Empty<string>();
            }

            Array.Sort(directories, StringComparer.OrdinalIgnoreCase);
            foreach (var directory in directories)
            {
                token.ThrowIfCancellationRequested();
                TakeTree(Path.GetFileName(directory), directory, 0);
            }

            items.Sort((a, b) =>
            {
                var byScene = string.Compare(a.Scene, b.Scene, StringComparison.OrdinalIgnoreCase);
                if (byScene != 0) return byScene;
                var byShot = string.Compare(a.ShotKey, b.ShotKey, StringComparison.OrdinalIgnoreCase);
                return byShot != 0 ? byShot : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });

            foreach (var key in items.Select(i => i.Scene).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                scenes.Add(notes.TryGetValue(key, out var kept) ? kept : new SceneEntry { Key = key });
            }

            // A folder that could not be read is not a folder whose files were deleted: what
            // the last scan found there stays in the index instead of disappearing.
            LastUnreadable = unreadable;
            if (unreadable.Count > 0)
            {
                var seen = items.Select(i => i.Relative).ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (var old in known.Values)
                {
                    if (seen.Contains(old.Relative)) continue;
                    if (unreadable.Any(u => old.Path.StartsWith(u, StringComparison.OrdinalIgnoreCase))) items.Add(old);
                }
                items.Sort((a, b) =>
                {
                    var byScene = string.Compare(a.Scene, b.Scene, StringComparison.OrdinalIgnoreCase);
                    if (byScene != 0) return byScene;
                    var byShot = string.Compare(a.ShotKey, b.ShotKey, StringComparison.OrdinalIgnoreCase);
                    return byShot != 0 ? byShot : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
                });
            }

            index.Items = items;
            index.Scenes = scenes;
            index.RecomputeVariants();
            index.UpdatedAt = DateTimeOffset.Now;

            progress(index, count);
            Save(index);
            Log.Info($"Index: {index.Name} has {items.Count} files in {scenes.Count} scenes");
            return index;
        }, token);
    }

    private static long SafeLength(string file)
    {
        try
        {
            return new FileInfo(file).Length;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    /// <summary>
    /// The shot a file belongs to, so takes of the same shot group together while two
    /// different frames from the same camera stay apart: DSC_0142, DSC_0142_01, DSC_0142 copy
    /// and DSC_0142 (1) are one shot; DSC_0143 is its own.
    /// </summary>
    public static string ShotKeyOf(string file)
    {
        var stem = Path.GetFileNameWithoutExtension(file);

        // a numbered take after an already numbered name: DSC_0142_01
        var m = System.Text.RegularExpressions.Regex.Match(stem, @"^(.*\d{3,})[-_ ](\d{1,2})$");
        if (m.Success) return m.Groups[1].Value;

        // an explicit version: shot_v2
        m = System.Text.RegularExpressions.Regex.Match(stem, @"^(.*?)[-_ ]v\d+$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (m.Success) return m.Groups[1].Value;

        // a duplicate marker: shot (1), shot copy
        m = System.Text.RegularExpressions.Regex.Match(stem, @"^(.*?)\s*\(\d+\)$");
        if (m.Success) return m.Groups[1].Value;

        m = System.Text.RegularExpressions.Regex.Match(stem, @"^(.*?)[-_ ]?copy(\s+\d+)?$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (m.Success) return m.Groups[1].Value;

        return stem;
    }
}

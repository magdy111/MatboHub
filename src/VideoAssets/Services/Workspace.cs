using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using VideoAssets.Models;

namespace VideoAssets.Services;

/// <summary>
/// What is open right now: the projects he added, the one on screen, and the index behind
/// it. Every page reads from here, so switching pages never re-reads the disk.
/// </summary>
public static class Workspace
{
    private static readonly object Gate = new();
    private static DispatcherQueue? _ui;
    private static CancellationTokenSource? _scan;
    private static bool _dirty;
    private static bool _again;

    public static AppSettings Settings { get; private set; } = new();
    public static ProjectIndex? Current { get; private set; }
    public static string CurrentId => Settings.CurrentId;

    /// <summary>A scene another page asked to open, read once by the scenes page.</summary>
    public static string PendingScene { get; set; } = "";

    /// <summary>What is typed in the search box, shared by the pages.</summary>
    public static string Search { get; private set; } = "";

    public static event EventHandler? SearchChanged;

    public static void SetSearch(string text)
    {
        var value = (text ?? "").Trim();
        if (value == Search) return;

        Search = value;
        SearchChanged?.Invoke(null, EventArgs.Empty);
    }
    public static bool Busy { get; private set; }
    // The status line is kept as its English sentence plus the numbers, and read back in the
    // current language. Switching language re-reads it instead of leaving the old one on screen.
    // A drop says one sentence and then, after it, what it could not do; each part is kept as
    // its own sentence so both are read back in the language on screen.
    private static string _statusKey = "";
    private static object[] _statusArgs = Array.Empty<object>();
    private static readonly List<(string Key, object[] Args)> StatusMore = new();

    public static string Status
    {
        get
        {
            if (string.IsNullOrEmpty(_statusKey)) return "";

            var text = Loc.F(_statusKey, _statusArgs);
            foreach (var (key, args) in StatusMore) text += " \u00b7 " + Loc.F(key, args);
            return text;
        }
    }

    /// <summary>The current project changed: another tab, or the same one re-read.</summary>
    public static event EventHandler? Changed;

    /// <summary>Files arrived while a folder was being indexed.</summary>
    public static event EventHandler? Grew;

    public static event EventHandler? StatusChanged;

    private static string SettingsFile => Path.Combine(Log.DataDirectory, "settings.json");

    public static void Attach(DispatcherQueue queue) => _ui = queue;

    public static void Load()
    {
        try
        {
            Directory.CreateDirectory(Log.DataDirectory);
            if (File.Exists(SettingsFile))
            {
                var json = File.ReadAllText(SettingsFile);
                Settings = JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
            }
        }
        catch (Exception ex)
        {
            Log.Error("Workspace: settings could not be read", ex);
            Settings = new AppSettings();
        }

        if (Settings.Projects.Count == 0)
        {
            Changed?.Invoke(null, EventArgs.Empty);
            return;
        }

        var current = Settings.Projects.FirstOrDefault(p => p.Id == Settings.CurrentId) ?? Settings.Projects[0];
        Settings.CurrentId = current.Id;
        Current = IndexService.Load(current.Id);

        if (Current is null)
        {
            Log.Warn($"Workspace: the index for {current.Folder} is missing, it will be read again");
            Current = new ProjectIndex
            {
                Id = current.Id,
                Name = current.Name,
                Folder = current.Folder
            };
        }

        Changed?.Invoke(null, EventArgs.Empty);

        // An index that is missing or empty is read again: opening the app on an empty grid
        // with no message is not something he should have to work out.
        if (Current is not null && Current.Items.Count == 0) _ = RescanAsync();
    }

    public static void Save()
    {
        try
        {
            Directory.CreateDirectory(Log.DataDirectory);
            var json = JsonSerializer.Serialize(Settings, new JsonSerializerOptions { WriteIndented = true });
            var temp = SettingsFile + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, SettingsFile, overwrite: true);
            if (Current is not null) IndexService.Save(Current);
            _dirty = false;
        }
        catch (Exception ex)
        {
            Log.Error("Workspace: settings could not be saved", ex);
        }
    }

    public static void Flush()
    {
        lock (Gate)
        {
            if (_dirty) Save();
        }
    }

    /// <summary>Anything that changes a note, a favourite or a mark comes through here.</summary>
    public static void Touch()
    {
        _dirty = true;
        var timer = new Timer(_ =>
        {
            lock (Gate)
            {
                if (_dirty) Save();
            }
        }, null, 700, Timeout.Infinite);
        GC.KeepAlive(timer);
    }

    public static async Task AddFolderAsync(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return;

        var id = IndexService.IdFor(folder);
        var existing = Settings.Projects.FirstOrDefault(p => p.Id == id);
        if (existing is null)
        {
            existing = new ProjectRef { Id = id, Name = Path.GetFileName(folder.TrimEnd('\\', '/')), Folder = folder };
            if (string.IsNullOrWhiteSpace(existing.Name)) existing.Name = folder;
            Settings.Projects.Add(existing);
        }

        Settings.CurrentId = id;
        Save();

        var index = IndexService.Load(id) ?? new ProjectIndex
        {
            Id = id,
            Name = existing.Name,
            Folder = existing.Folder
        };

        Current = index;
        Changed?.Invoke(null, EventArgs.Empty);
        await RescanAsync();
    }

    public static void SwitchTo(string id)
    {
        var project = Settings.Projects.FirstOrDefault(p => p.Id == id);
        if (project is null) return;

        _scan?.Cancel(); // the walk belongs to the project leaving the screen
        Settings.CurrentId = id;
        Current = IndexService.Load(id) ?? new ProjectIndex { Id = id, Name = project.Name, Folder = project.Folder };
        Save();
        Changed?.Invoke(null, EventArgs.Empty);

        if (Current.Items.Count == 0) _ = RescanAsync();
    }

    /// <summary>
    /// Takes the folder out of the list. The index file stays where it is, so his notes,
    /// scripts and favourites are still there if he points the app at that folder again.
    /// </summary>
    /// <summary>
    /// The folder behind a project was renamed or moved. Point the project at the folder he
    /// picks and read it again: the id, the notes and the favourites stay, because the index
    /// file is keyed by the id, not by the path.
    /// </summary>
    public static async Task<bool> RelinkAsync(string id, string folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return false;

        var project = Settings.Projects.FirstOrDefault(p => p.Id == id);
        if (project is null) return false;

        project.Folder = folder;
        if (string.IsNullOrWhiteSpace(project.Name)) project.Name = Path.GetFileName(folder.TrimEnd('\\', '/'));
        Settings.CurrentId = id;

        _scan?.Cancel(); // the walk belongs to the old path
        var index = Current is not null && Current.Id == id
            ? Current
            : IndexService.Load(id) ?? new ProjectIndex { Id = id, Name = project.Name, Folder = folder };

        Current = IndexService.Relink(index, folder);
        Save();
        Changed?.Invoke(null, EventArgs.Empty);
        await RescanAsync();
        return true;
    }

    /// <summary>
    /// Asks before taking a project off the list, and only removes it when the answer is yes.
    /// The question itself is passed in so this stays testable without a window.
    /// </summary>
    public static async Task<bool> RemoveConfirmedAsync(string id, Func<ProjectRef?, Task<bool>> ask)
    {
        var project = Settings.Projects.FirstOrDefault(p => p.Id == id);
        if (project is null) return false;
        if (ask is not null && !await ask(project).ConfigureAwait(false)) return false;
        Remove(id);
        return true;
    }

    public static void Remove(string id)
    {
        var leaving = Current is not null && Current.Id == id ? Current : null;
        Settings.Projects.RemoveAll(p => p.Id == id);

        if (Settings.CurrentId == id)
        {
            Settings.CurrentId = Settings.Projects.FirstOrDefault()?.Id ?? "";
            Current = string.IsNullOrEmpty(Settings.CurrentId) ? null : IndexService.Load(Settings.CurrentId);
        }

        // Whatever was typed into the project being removed is written before it leaves the
        // screen, otherwise the last edit is lost.
        if (leaving is not null) IndexService.Save(leaving);
        Save();
        Changed?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>
    /// Read the folder again. Batches land on the UI thread as they come in, so the grid
    /// fills in while he is already looking at it, and switching project cancels the walk.
    /// </summary>
    public static async Task RescanAsync()
    {
        var index = Current;
        if (index is null) return;

        lock (Gate)
        {
            // A folder added while a walk is running used to be dropped: the new project
            // stayed empty until he switched away and back. The running walk now hands over
            // to one more when it finishes.
            if (Busy) { _again = true; return; }
            Busy = true;
        }
        SetStatus("Reading the folder\u2026");

        _scan?.Cancel();
        _scan = new CancellationTokenSource();
        var token = _scan.Token;

        try
        {
            var last = 0;
            await IndexService.ScanAsync(index, (_, count) =>
            {
                if (count - last < 400 && count != 0) return;
                last = count;
                Post(() =>
                {
                    SetStatus("Reading the folder\u2026 {0} files", count);
                    Grew?.Invoke(null, EventArgs.Empty);
                });
            }, token);

            Post(() =>
            {
                var unread = IndexService.LastUnreadable.Count;
                if (unread > 0)
                {
                    SetStatus("{0} files \u00b7 indexed {1} \u00b7 {2} folders could not be read", index.Items.Count, index.UpdatedAt.ToString("HH:mm"), unread);
                }
                else
                {
                    SetStatus("{0} files \u00b7 indexed {1}", index.Items.Count, index.UpdatedAt.ToString("HH:mm"));
                }
                Log.Info($"Index: done, {index.Items.Count} files, {unread} unreadable folders");
                Changed?.Invoke(null, EventArgs.Empty);
            });
        }
        catch (OperationCanceledException)
        {
            Log.Info("Index: the walk was cancelled");
        }
        catch (Exception ex)
        {
            Log.Error("Index: the folder could not be read", ex);
            Post(() => SetStatus("The folder could not be read. See the log."));
        }
        finally
        {
            bool again;
            lock (Gate)
            {
                Busy = false;
                again = _again;
                _again = false;
            }
            Post(() => StatusChanged?.Invoke(null, EventArgs.Empty));
            if (again) _ = RescanAsync();
        }
    }

    public static void SetStatus(string english, params object[] args)
    {
        _statusKey = english ?? "";
        _statusArgs = args ?? Array.Empty<object>();
        StatusMore.Clear();
        StatusChanged?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>One more thing the status line should say, after the sentence it already says.</summary>
    public static void AddStatus(string english, params object[] args)
    {
        StatusMore.Add((english ?? "", args ?? Array.Empty<object>()));
        StatusChanged?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>
    /// Files that a drop copied into the project. They go into the index as they are and the
    /// page is told, so the scene, its count and its grid change on screen without walking the
    /// folder again.
    /// </summary>
    public static void FilesAdded(IReadOnlyList<string> files, string openScene)
    {
        var index = Current;
        if (index is null || files.Count == 0) return;

        IndexService.Added(index, files);

        // The scene the files went into is the one to look at, whether it is new or already there.
        if (!string.IsNullOrEmpty(openScene)) PendingScene = openScene;

        Changed?.Invoke(null, EventArgs.Empty);
    }

    private static void Post(Action action)
    {
        if (_ui is null)
        {
            action();
            return;
        }

        if (!_ui.TryEnqueue(() => action())) action();
    }

    public static IReadOnlyList<MediaItem> Favourites(bool? videos = null)
    {
        var index = Current;
        if (index is null) return Array.Empty<MediaItem>();

        var items = index.Items.Where(i => i.Favourite);
        if (videos is { } wantVideo) items = items.Where(i => i.IsVideo == wantVideo);
        return items.ToList();
    }

    public static IReadOnlyList<MediaItem> Used()
    {
        var index = Current;
        if (index is null) return Array.Empty<MediaItem>();
        return index.Items.Where(i => i.Used).ToList();
    }

    public static string CountsFor(string sceneKey)
    {
        var index = Current;
        if (index is null) return "";

        var items = index.InScene(sceneKey).ToList();
        var clips = items.Count(i => i.IsVideo);
        return Loc.F("{0} items \u00b7 {1} clips \u00b7 {2} stills", items.Count, clips, items.Count - clips);
    }
}

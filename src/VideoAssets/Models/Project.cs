using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace VideoAssets.Models;

/// <summary>One file in a project. Everything here except Path is saved in the index.</summary>
public sealed class MediaItem
{
    public string Relative { get; set; } = "";
    public string Scene { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsVideo { get; set; }
    public long Bytes { get; set; }
    public double Duration { get; set; }
    public string ShotKey { get; set; } = "";
    public int Variants { get; set; } = 1;
    public bool Favourite { get; set; }
    public bool Used { get; set; }

    [JsonIgnore] public string Path { get; set; } = "";

    [JsonIgnore] public string Ext => System.IO.Path.GetExtension(Name).TrimStart('.').ToUpperInvariant();

    [JsonIgnore] public string DurationText => Duration <= 0 ? "" :
        TimeSpan.FromSeconds(Duration).TotalHours >= 1
            ? TimeSpan.FromSeconds(Duration).ToString(@"h\:mm\:ss")
            : TimeSpan.FromSeconds(Duration).ToString(@"mm\:ss");
}

/// <summary>A scene's words: the note he writes and the script for that scene.</summary>
public sealed class SceneEntry
{
    public string Key { get; set; } = "";
    public string Note { get; set; } = "";
    public string Script { get; set; } = "";
}

/// <summary>
/// One project folder, indexed. Keyed by relative path so the folder can be moved or
/// re-mounted and the notes still land on the right files. Schema is versioned: a later
/// version adds fields, it does not change these.
/// </summary>
public sealed class MediaMark
{
    public bool Favourite { get; set; }
    public bool Used { get; set; }
}

public sealed class ProjectIndex
{
    public int Schema { get; set; } = 1;
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Folder { get; set; } = "";
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.Now;
    public List<MediaItem> Items { get; set; } = new();
    public List<SceneEntry> Scenes { get; set; } = new();

    /// <summary>Marks by relative path. Entries are never removed, so a file that comes back
    /// after its folder was renamed is still marked.</summary>
    public Dictionary<string, MediaMark> Marks { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Remembers the marks of everything currently in the index.</summary>
    public void RememberMarks()
    {
        foreach (var item in Items)
        {
            if (!Marks.TryGetValue(item.Relative, out var mark)) { mark = new MediaMark(); Marks[item.Relative] = mark; }
            mark.Favourite = item.Favourite;
            mark.Used = item.Used;
        }
    }

    public SceneEntry Scene(string key)
    {
        var found = Scenes.FirstOrDefault(s => s.Key == key);
        if (found is not null) return found;

        found = new SceneEntry { Key = key };
        Scenes.Add(found);
        return found;
    }

    public IReadOnlyList<string> SceneKeys()
    {
        var keys = Items.Select(i => i.Scene).Distinct().ToList();
        keys.Sort(StringComparer.OrdinalIgnoreCase);
        return keys;
    }

    public IEnumerable<MediaItem> InScene(string key) => Items.Where(i => i.Scene == key);

    /// <summary>How many files share this shot, so a variant reads as a variant.</summary>
    public void RecomputeVariants()
    {
        // Windows hands the same shot back as DSC_0142 and dsc_0142 after a rename, so the
        // grouping ignores case: two files of one shot are one variant, not two.
        foreach (var group in Items.GroupBy(i => ((i.Scene ?? "").ToLowerInvariant(), (i.ShotKey ?? "").ToLowerInvariant())))
        {
            var count = group.Count();
            foreach (var item in group) item.Variants = count;
        }
    }
}

/// <summary>A project as remembered between runs.</summary>
public sealed class ProjectRef
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Folder { get; set; } = "";
}

public sealed class AppSettings
{
    public List<ProjectRef> Projects { get; set; } = new();
    public string CurrentId { get; set; } = "";
    public int WindowWidth { get; set; }
    public int WindowHeight { get; set; }

    /// <summary>"en" or "ar". The language switch in the top bar writes it.</summary>
    public string Language { get; set; } = "en";
}

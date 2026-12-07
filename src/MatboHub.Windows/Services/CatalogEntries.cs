using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using MatboHub.Models;

namespace MatboHub.Services;

/// <summary>
/// The app list the Hub works from: the apps compiled into it, plus any app the catalog knows
/// that it does not. That is what lets an app be added without shipping a new Hub, while the
/// compiled list stays the floor a cold, offline machine starts from.
/// </summary>
public static class CatalogEntries
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    private static IReadOnlyList<RegistryEntry>? _merged;

    public static IReadOnlyList<RegistryEntry> Merged(IReadOnlyList<RegistryEntry> compiled)
    {
        if (_merged is not null) return _merged;

        var known = new HashSet<string>(compiled.Select(e => e.Id), StringComparer.OrdinalIgnoreCase);
        var list = new List<RegistryEntry>(compiled);

        try
        {
            var stored = CatalogStore.Load();
            var catalog = stored is null ? null : JsonSerializer.Deserialize<Catalog>(stored.Json, Options);

            foreach (var app in catalog?.Apps ?? new List<CatalogApp>())
            {
                if (string.IsNullOrWhiteSpace(app.Id) || known.Contains(app.Id)) continue;

                // A renamed app is not a second app. The old id can still be in a cached catalog
                // written before the rename, and listing it would offer an app whose only build
                // is the one the rename already carried over.
                if (AppRegistry.Retired.TryGetValue(app.Id, out var successor))
                {
                    Log.Info($"Catalog: {app.Id} is retired in favour of {successor}, so it is not listed");
                    continue;
                }

                // A name is the least an app needs. A catalog entry without one is a half-written
                // entry, and a nameless row on the page is worse than not showing it at all.
                if (string.IsNullOrWhiteSpace(app.Name))
                {
                    Log.Warn($"Catalog: {app.Id} has no name in the catalog, so it is not listed");
                    continue;
                }

                // An app the Hub has never heard of, described entirely by the catalog: its name,
                // its one line, its category and its features, in both languages.
                list.Add(new RegistryEntry
                {
                    Id = app.Id,
                    Name = app.Name,
                    Description = app.Description,
                    DescriptionAr = app.DescriptionAr,
                    DescriptionLongAr = app.DescriptionLongAr,
                    Beta = app.Beta,
                    Glyph = string.IsNullOrWhiteSpace(app.Glyph) ? "\uE7B8" : app.Glyph,
                    Repo = RepoFor(app),
                    Notes = app.Notes,
                    Category = app.Category,
                    CategoryAr = app.CategoryAr,
                    Features = app.Features,
                    FeaturesAr = app.FeaturesAr,
                    DataFolder = app.DataFolder
                });

                known.Add(app.Id);
                Log.Info($"Catalog: {app.Id} is listed by the catalog, not by this build");
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Catalog: the extra apps could not be added ({ex.Message})");
        }

        _merged = list;
        return list;
    }

    /// <summary>A catalog app still installs from a repository release when it names one.</summary>
    private static string RepoFor(CatalogApp app) =>
        string.IsNullOrWhiteSpace(app.Repo) ? "magdy111/MatboHub" : app.Repo;

    /// <summary>Forgets the merged list so the next read picks up a newer catalog.</summary>
    public static void Refresh() => _merged = null;
}

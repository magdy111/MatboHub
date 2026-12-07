using System;
using System.IO;
using System.Text.Json;

namespace MatboHub.Services;

/// <summary>The catalog the Hub last read and was allowed to keep.</summary>
public sealed class StoredCatalog
{
    public string Address { get; set; } = "";
    public string Trust { get; set; } = "None";
    public DateTimeOffset FetchedAt { get; set; }
    public string Json { get; set; } = "";

    public CatalogTrust TrustValue =>
        Enum.TryParse<CatalogTrust>(Trust, ignoreCase: true, out var parsed) ? parsed : CatalogTrust.None;
}

/// <summary>
/// The last good catalog on disk, so a cold start with no network still shows apps, and a
/// catalog that fails its check falls back to the last one that passed instead of to nothing.
/// </summary>
public static class CatalogStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = false };
    private static string FilePath => Path.Combine(Log.DataDirectory, "catalog-last.json");

    public static StoredCatalog? Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return null;
            var stored = JsonSerializer.Deserialize<StoredCatalog>(File.ReadAllText(FilePath), Options);
            return string.IsNullOrWhiteSpace(stored?.Json) ? null : stored;
        }
        catch (Exception ex)
        {
            Log.Warn($"Catalog: the saved copy could not be read ({ex.Message})");
            return null;
        }
    }

    public static void Save(byte[] bytes, string address, CatalogTrust trust)
    {
        try
        {
            Directory.CreateDirectory(Log.DataDirectory);
            var stored = new StoredCatalog
            {
                Address = address,
                Trust = trust.ToString(),
                FetchedAt = DateTimeOffset.Now,
                Json = System.Text.Encoding.UTF8.GetString(bytes)
            };
            File.WriteAllText(FilePath, JsonSerializer.Serialize(stored, Options));
        }
        catch (Exception ex)
        {
            Log.Warn($"Catalog: the copy could not be saved ({ex.Message})");
        }
    }
}

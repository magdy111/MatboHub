using System;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MatboHub.Models;

namespace MatboHub.Services;

/// <summary>The catalog and how far it can be trusted.</summary>
public sealed class CatalogFetch
{
    public Catalog? Catalog { get; set; }
    public CatalogTrust Trust { get; set; }
    public bool FromCache { get; set; }
    public string Address { get; set; } = "";
}

public static class CatalogClient
{
    /// <summary>
    /// The catalog the Hub reads when nobody has set an address. It is compiled in so a fresh
    /// machine needs nothing typed into Settings before it can see the apps.
    /// </summary>
    public const string OfficialAddress = "https://raw.githubusercontent.com/magdy111/MatboHub/main/catalog.json";

    private static readonly HttpClient Http = CreateClient();

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("MatboHub-Windows/0.1");
        return client;
    }

    public static string Address(string? configured) =>
        string.IsNullOrWhiteSpace(configured) ? OfficialAddress : configured.Trim();

    public static bool IsOfficial(string address) =>
        string.Equals(address.Trim().TrimEnd('/'), OfficialAddress, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Reads the catalog and decides what it is worth. The official address must carry a
    /// signature this build can check; an address the person typed is trusted by its own
    /// checksums, and the answer says which of the two happened.
    /// </summary>
    public static async Task<CatalogFetch> FetchAsync(string? configured, CancellationToken token)
    {
        var address = Address(configured);
        var official = IsOfficial(address);

        try
        {
            var bytes = await Http.GetByteArrayAsync(address, token).ConfigureAwait(false);
            var parsed = JsonSerializer.Deserialize<Catalog>(Encoding.UTF8.GetString(bytes), Options);
            if (parsed is null) throw new InvalidOperationException("the catalog was empty");

            var trust = CatalogTrust.Pasted;

            if (official)
            {
                if (!CatalogKey.IsConfigured)
                {
                    // No key in this build yet: unsigned is stated, never claimed as verified.
                    trust = CatalogTrust.OfficialUnsigned;
                }
                else
                {
                    var signature = await TryReadSignatureAsync(address, token).ConfigureAwait(false);
                    if (CatalogKey.Verify(bytes, signature))
                    {
                        trust = CatalogTrust.OfficialSigned;
                    }
                    else
                    {
                        Log.Warn("Catalog: the official catalog did not pass its signature check");
                        return Fallback(address, CatalogTrust.Unverified);
                    }
                }
            }

            CatalogStore.Save(bytes, address, trust);
            Log.Info($"Catalog: {parsed.Apps.Count} app(s) read from {address} ({trust})");
            return new CatalogFetch { Catalog = parsed, Trust = trust, Address = address };
        }
        catch (Exception ex)
        {
            Log.Warn($"Catalog: could not be read from {address} ({ex.GetType().Name}: {ex.Message})");
            return Fallback(address, official ? CatalogTrust.Unverified : CatalogTrust.Pasted);
        }
    }

    /// <summary>The last copy that was allowed to be kept, when this read cannot be trusted.</summary>
    private static CatalogFetch Fallback(string address, CatalogTrust trust)
    {
        var stored = CatalogStore.Load();
        if (stored is null)
        {
            return new CatalogFetch { Trust = trust, Address = address };
        }

        try
        {
            var catalog = JsonSerializer.Deserialize<Catalog>(stored.Json, Options);
            if (catalog is null) return new CatalogFetch { Trust = trust, Address = address };

            Log.Info($"Catalog: using the copy saved at {stored.FetchedAt:HH:mm} on {stored.FetchedAt:d}");
            return new CatalogFetch
            {
                Catalog = catalog,
                Trust = trust,
                FromCache = true,
                Address = stored.Address
            };
        }
        catch (Exception ex)
        {
            Log.Warn($"Catalog: the saved copy could not be parsed ({ex.Message})");
            return new CatalogFetch { Trust = trust, Address = address };
        }
    }

    private static async Task<string> TryReadSignatureAsync(string address, CancellationToken token)
    {
        try
        {
            return await Http.GetStringAsync(address + ".sig", token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log.Warn($"Catalog: no signature beside {address} ({ex.GetType().Name})");
            return "";
        }
    }
}

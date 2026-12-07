using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading.Tasks;
using MatboHub.Models;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using Windows.UI;

namespace MatboHub.Services;

/// <summary>
/// The colour an app's icon is made of, read from the icon itself.
///
/// A card's poster is built from this and nothing else, so the shapes on a card belong to that
/// app without any of them being the icon. The reading is weighted towards pixels that carry
/// colour, so a warm icon gives a warm poster and a grey icon gives none at all rather than an
/// invented tint. Nothing is painted by hand: the same icon gives the same colour on every
/// launch, because the answer comes from the picture.
/// </summary>
public static class IconColours
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private static readonly Dictionary<string, Color?> Cache = new();

    /// <summary>The colour of the app's icon, or null when the icon has none worth using.</summary>
    public static async Task<Color?> OfAsync(AppRow row)
    {
        var key = row.Id + "|" + row.IconUrl;
        lock (Cache)
        {
            if (Cache.TryGetValue(key, out var known)) return known;
        }

        Color? colour = null;
        try
        {
            var bytes = await BytesAsync(row);
            if (bytes is not null && bytes.Length > 0) colour = await AverageAsync(bytes);
        }
        catch (Exception ex)
        {
            Log.Warn($"Poster: the colour of {row.Id}'s icon could not be read ({ex.Message})");
        }

        lock (Cache)
        {
            Cache[key] = colour;
        }

        return colour;
    }

    private static async Task<byte[]?> BytesAsync(AppRow row) => await BytesAsync(row.IconUrl);

    private static async Task<byte[]?> BytesAsync(string? address)
    {
        if (string.IsNullOrWhiteSpace(address)) return null;
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri)) return null;
        return await Http.GetByteArrayAsync(uri);
    }

    /// <summary>
    /// The colour of the app's card picture. The card is what a page is tinted from, because it is
    /// the picture he actually sees; the icon is only used where there is no card.
    /// </summary>
    public static async Task<Color?> OfCardAsync(AppRow row)
    {
        var key = row.Id + "|card|" + row.CardUrl;
        lock (Cache)
        {
            if (Cache.TryGetValue(key, out var known)) return known;
        }

        Color? colour = null;
        try
        {
            var bytes = await BytesAsync(row.CardUrl);
            if (bytes is not null && bytes.Length > 0) colour = await AverageAsync(bytes);
        }
        catch (Exception ex)
        {
            Log.Warn($"Theme: the colour of {row.Id}'s card could not be read ({ex.Message})");
        }

        lock (Cache)
        {
            Cache[key] = colour;
        }

        return colour;
    }

    private static async Task<Color?> AverageAsync(byte[] bytes)
    {
        using var stream = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(stream))
        {
            writer.WriteBytes(bytes);
            await writer.StoreAsync();
            await writer.FlushAsync();
            writer.DetachStream();
        }

        stream.Seek(0);
        var decoder = await BitmapDecoder.CreateAsync(stream);
        var data = await decoder.GetPixelDataAsync(
            BitmapPixelFormat.Bgra8,
            BitmapAlphaMode.Premultiplied,
            new BitmapTransform { ScaledWidth = 40, ScaledHeight = 40 },
            ExifOrientationMode.IgnoreExifOrientation,
            ColorManagementMode.DoNotColorManage);

        var pixels = data.DetachPixelData();

        double red = 0, green = 0, blue = 0, weight = 0, saturationSum = 0, counted = 0;
        for (var i = 0; i + 3 < pixels.Length; i += 4)
        {
            if (pixels[i + 3] < 40) continue;

            double b = pixels[i], g = pixels[i + 1], r = pixels[i + 2];
            var high = Math.Max(r, Math.Max(g, b));
            var low = Math.Min(r, Math.Min(g, b));

            // Colour, not brightness: a grey icon stays grey and a warm one stays warm.
            var saturation = (high - low) / 255.0;
            var w = 0.15 + saturation;

            red += r * w;
            green += g * w;
            blue += b * w;
            weight += w;

            saturationSum += saturation;
            counted++;
        }

        if (weight <= 0 || counted == 0) return null;

        // An icon with almost no colour in it has no colour to lend a poster.
        if (saturationSum / counted < 0.06) return null;

        var colour = Color.FromArgb(255, (byte)(red / weight), (byte)(green / weight), (byte)(blue / weight));

        // A near-black or near-white average is a shadow, not a colour: lift it into a range where
        // shapes can actually be seen.
        var brightness = (colour.R + colour.G + colour.B) / 3.0;
        if (brightness < 48) colour = PosterArt.Lift(colour, 1.9);
        if (brightness > 215) colour = PosterArt.Lift(colour, 0.72);

        return colour;
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using MatboHub.Models;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace MatboHub.Services;

/// <summary>
/// The picture on an app card, from three sources in this order: the Start menu shortcut of an
/// installed app (the shell's own thumbnail, so it cannot drift from the app), then the 256 px
/// icon published with the release, then the drawn placeholder. The published icon is kept on
/// disk, so the list shows it on a machine that is offline and never fetches it twice. Which of
/// the three was used is written to the log once per app per launch, so a report says why a card
/// kept the letter instead of making the next person guess.
/// </summary>
public static class AppIcons
{
    private static readonly Dictionary<string, ImageSource> Cache = new();
    private static readonly HashSet<string> Logged = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HttpClient Http = CreateHttp();

    private static HttpClient CreateHttp()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("MatboHub-Windows/0.1");
        return client;
    }

    public static void Fill(Border host, AppRow row)
    {
        if (Cache.TryGetValue(Key(row), out var cached))
        {
            Show(host, cached);
            return;
        }

        _ = Load(host, row);
    }

    /// <summary>
    /// The picture Fill would put on a card, for a surface that places it itself: the hero art
    /// draws the mark on a canvas of its own. Same memory cache, same file on disk, same three
    /// sources in the same order, so the hero and the tile can never show different pictures.
    /// A URL that cannot be reached is null, never an error, and the caller keeps what it drew.
    /// </summary>
    public static async Task<ImageSource?> SourceForAsync(AppRow row)
    {
        var key = Key(row);
        if (Cache.TryGetValue(key, out var cached)) return cached;

        var (source, from) = await ForRow(row);
        Note(row, from);
        if (source is null) return null;

        Cache[key] = source;
        return source;
    }

    private static string Key(AppRow row) => row.Id + "|" + row.InstalledVersion + "|" + row.IconUrl;

    private static async Task Load(Border host, AppRow row)
    {
        try
        {
            var source = await SourceForAsync(row);
            if (source is null) return;

            Show(host, source);
        }
        catch (Exception ex)
        {
            Note(row, "the drawn placeholder");
            Log.Warn($"Icon: {row.Id} kept the drawn placeholder ({ex.Message})");
        }
    }

    private static async Task<(ImageSource? Source, string From)> ForRow(AppRow row)
    {
        // The app's own published icon comes first, installed or not, so a card always shows
        // the picture the app was given. The shell's picture of the Start menu shortcut is next
        // (an exe with no icon of its own shows a generic one there), then the drawn tile.
        var published = await FromPublished(row);
        if (published is not null) return (published, "the icon published with the release");

        if (!string.IsNullOrEmpty(row.InstalledVersion))
        {
            var link = string.Equals(row.Id, "matbo-hub", StringComparison.OrdinalIgnoreCase)
                ? ShortcutService.ShortcutPath
                : ShortcutService.AppShortcutPath(row.Title);

            var fromShell = await FromShortcut(link);
            if (fromShell is not null) return (fromShell, "the Start menu shortcut");
        }

        return (null, "the drawn placeholder");
    }

    /// <summary>
    /// The shell's own picture for a shortcut, which for an app entry is the icon of the exe it
    /// points at. Nothing is copied out of the app, and nothing is written anywhere.
    /// </summary>
    private static async Task<ImageSource?> FromShortcut(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;

            // The shell's icon, read through GDI on a worker thread and encoded in memory. The
            // same picture used to come from Windows.Storage on the UI thread, and that call is
            // what took the whole process down at startup with a stowed exception.
            var icon = await Task.Run(() => ShellIcon.Pixels(path));
            if (icon is null) return null;

            var (width, height, bgra) = icon.Value;
            using var png = new Windows.Storage.Streams.InMemoryRandomAccessStream();
            var encoder = await Windows.Graphics.Imaging.BitmapEncoder.CreateAsync(
                Windows.Graphics.Imaging.BitmapEncoder.PngEncoderId, png);
            encoder.SetPixelData(
                Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8,
                Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied,
                (uint)width,
                (uint)height,
                96,
                96,
                bgra);
            await encoder.FlushAsync();
            png.Seek(0);

            var image = new BitmapImage();
            await image.SetSourceAsync(png);
            return image;
        }
        catch (Exception ex)
        {
            Log.Warn($"Icon: the shell gave no icon for {Path.GetFileName(path)} ({ex.Message})");
            return null;
        }
    }

    /// <summary>
    /// The icon published with the release, fetched once and kept on disk. A card that is drawn
    /// before the download finishes shows the placeholder for that moment and the icon as soon as
    /// it lands, because the download finishes onto the card that asked for it.
    /// </summary>
    private static async Task<ImageSource?> FromPublished(AppRow row)
    {
        if (string.IsNullOrWhiteSpace(row.IconUrl)) return null;
        if (!Uri.TryCreate(row.IconUrl, UriKind.Absolute, out var uri)) return null;
        return await FetchAsync(row.Id, row.IconUrl, uri);
    }

    /// <summary>
    /// Any picture the catalog points at, fetched once and kept on disk: the icon a release
    /// published, and the card art that lives in the repository. The file name carries a hash of
    /// the URL, so a new picture is a new file and one that never changes is never fetched twice,
    /// and a picture that cannot be reached is null rather than an error.
    /// </summary>
    public static async Task<ImageSource?> ImageForAsync(string id, string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return null;
        return await FetchAsync(id, url, uri);
    }

    private static async Task<ImageSource?> FetchAsync(string id, string url, Uri uri)
    {
        try
        {
            var path = CachePath(id, url);
            if (!File.Exists(path))
            {
                Directory.CreateDirectory(CacheFolder);
                var data = await Http.GetByteArrayAsync(uri);

                // An icon is a few kilobytes and a card is a few hundred. Anything far larger is
                // not a picture, and is not written to his disk.
                if (data.Length < 64 || data.Length > 4 * 1024 * 1024)
                {
                    Log.Warn($"Image: {id} published {data.Length} bytes, which is not a picture");
                    return null;
                }

                await File.WriteAllBytesAsync(path, data);
                Trim(id, path);
                Log.Info($"Image: {id} fetched {data.Length} bytes from the catalog");
            }

            // Decoded from the bytes rather than from a file address, so an unpackaged app has
            // nothing to resolve. A file that does not decode is removed and fetched next time.
            try
            {
                var bytes = await File.ReadAllBytesAsync(path);
                using var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream();
                await stream.WriteAsync(System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.AsBuffer(bytes));
                stream.Seek(0);
                var image = new BitmapImage();
                await image.SetSourceAsync(stream);
                return image;
            }
            catch (Exception decode)
            {
                Log.Warn($"Image: {id} file did not decode ({decode.Message}), removed");
                try { File.Delete(path); } catch { }
                return null;
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Image: {id} could not use {url} ({ex.Message})");
            return null;
        }
    }

    private static string CacheFolder => Path.Combine(Log.DataDirectory, "icons");

    /// <summary>The name carries a hash of the URL, so a new icon is a new file and never a stale one.</summary>
    private static string CachePath(string id, string url)
    {
        var hash = Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(url)));
        return Path.Combine(CacheFolder, id + "-" + hash[..12].ToLowerInvariant() + ".png");
    }

    /// <summary>One file per app: the cache holds the icon that is current, not a history of them.</summary>
    private static void Trim(string id, string keep)
    {
        try
        {
            foreach (var file in Directory.GetFiles(CacheFolder, id + "-*.png"))
            {
                if (!string.Equals(file, keep, StringComparison.OrdinalIgnoreCase)) File.Delete(file);
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Icon: the older icon files could not be removed ({ex.Message})");
        }
    }

    private static void Note(AppRow row, string from)
    {
        if (!Logged.Add(row.Id)) return;
        Log.Info($"Icon: {row.Id} uses {from}");
    }

    private static void Show(Border host, ImageSource source)
    {
        host.Background = null;
        host.Child = new Image { Source = source, Stretch = Stretch.UniformToFill };
    }
}

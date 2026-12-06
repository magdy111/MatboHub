using System;
using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Media.Imaging;
using VideoAssets.Models;
using Windows.Media.Editing;
using Windows.Storage;

namespace VideoAssets.Services;

public sealed class ThumbResult
{
    public BitmapImage? Image { get; init; }
    public double Duration { get; init; }
}

/// <summary>
/// Pictures for the tiles. A still is decoded by the XAML loader straight from the file at
/// display size, so nothing is copied. A clip gets one frame pulled out of it, cached in the
/// app's folder, and reused. Four at a time, so the disk is never the reason the window
/// stops answering.
/// </summary>
public static class ThumbService
{
    private const int Width = 320;
    private const int Height = 200;

    private static readonly SemaphoreSlim Gate = new(4, 4);
    private static readonly ThumbMemory<BitmapImage> Memory = new();

    public static string CacheDirectory => Path.Combine(Log.DataDirectory, "thumbs");

    public static async Task<ThumbResult> GetAsync(MediaItem item)
    {
        if (!item.IsVideo)
        {
            return new ThumbResult { Image = Still(item), Duration = 0 };
        }

        if (Memory.TryGetValue(ThumbKey.For(item, "m"), DateTime.UtcNow, out var known))
        {
            return new ThumbResult { Image = known, Duration = item.Duration };
        }

        var cache = CachePath(item);
        if (!File.Exists(cache))
        {
            await Gate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (!File.Exists(cache)) await ExtractAsync(item, cache).ConfigureAwait(false);
            }
            finally
            {
                Gate.Release();
            }
        }

        if (!File.Exists(cache))
        {
            // Not remembered forever: the file may be free the next time it is asked for.
            Memory.Failed(ThumbKey.For(item, "m"), DateTime.UtcNow);
            return new ThumbResult { Image = null, Duration = item.Duration };
        }

        var image = new BitmapImage(new Uri(cache));
        Memory.Succeeded(ThumbKey.For(item, "m"), image);
        return new ThumbResult { Image = image, Duration = item.Duration };
    }

    private static BitmapImage? Still(MediaItem item)
    {
        if (Memory.TryGetValue(item.Relative, DateTime.UtcNow, out var known)) return known;

        try
        {
            if (!File.Exists(item.Path)) return null;

            var image = new BitmapImage
            {
                DecodePixelWidth = Width,
                DecodePixelType = DecodePixelType.Logical,
                UriSource = new Uri(item.Path)
            };

            Memory.Succeeded(item.Relative, image);
            return image;
        }
        catch (Exception ex)
        {
            Log.Warn($"Thumbs: {item.Name} could not be read as a picture ({ex.Message})");
            return null;
        }
    }

    private static async Task ExtractAsync(MediaItem item, string cache)
    {
        try
        {
            Directory.CreateDirectory(CacheDirectory);

            var file = await StorageFile.GetFileFromPathAsync(item.Path);
            var clip = await MediaClip.CreateFromFileAsync(file);

            item.Duration = clip.OriginalDuration.TotalSeconds;

            var composition = new MediaComposition();
            composition.Clips.Add(clip);

            var at = clip.OriginalDuration > TimeSpan.FromSeconds(3)
                ? TimeSpan.FromSeconds(1)
                : TimeSpan.FromMilliseconds(clip.OriginalDuration.TotalMilliseconds / 3);

            var frame = await composition.GetThumbnailAsync(at, Width, Height, VideoFramePrecision.NearestFrame);
            if (frame is null) return;

            // ImageStream is an IRandomAccessStream, so this reads the JPEG the frame was
            // encoded as without going through a file first.
            using var input = frame.AsStreamForRead();
            // Written beside the cache and moved into place, so a kill leaves a file nothing
            // reads instead of a broken picture that would be reused for ever.
            var temp = cache + ".tmp";
            using (var output = File.Create(temp)) await input.CopyToAsync(output).ConfigureAwait(false);
            File.Move(temp, cache, overwrite: true);
        }
        catch (Exception ex)
        {
            Log.Warn($"Thumbs: no frame from {item.Name} ({ex.GetType().Name}: {ex.Message})");
        }
    }

    private static string CachePath(MediaItem item)
    {
        var stamp = "0";
        try
        {
            stamp = new FileInfo(item.Path).LastWriteTimeUtc.Ticks.ToString();
        }
        catch (Exception)
        {
            // a file that cannot be read still gets a stable key from its name
        }

        return Path.Combine(CacheDirectory, ThumbKey.For(item, stamp) + ".jpg");
    }

    public static long CacheSize()
    {
        try
        {
            if (!Directory.Exists(CacheDirectory)) return 0;
            long total = 0;
            foreach (var file in Directory.EnumerateFiles(CacheDirectory)) total += new FileInfo(file).Length;
            return total;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    public static void ClearCache()
    {
        try
        {
            Memory.Clear();
            if (!Directory.Exists(CacheDirectory)) return;
            foreach (var file in Directory.EnumerateFiles(CacheDirectory))
            {
                try
                {
                    File.Delete(file);
                }
                catch (Exception)
                {
                    // one locked frame is not worth stopping for
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Thumbs: the cache could not be cleared ({ex.Message})");
        }
    }
}

using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;
using ProjectArchiver.Core;
using ProjectArchiver.Pages;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace ProjectArchiver.Services;

/// <summary>
/// The app's own eyes. Started with <c>--capture &lt;folder&gt;</c> it walks its three pages in both
/// languages, writes a picture of each, and exits with the number of pages it could not draw.
///
/// A green build says the XAML compiles. It says nothing about whether a page looks right, and
/// nobody can see his screen from a runner. So the pictures are the check, the same way the Hub
/// photographs its own pages before a release.
///
/// Two pictures per page on purpose. The tree render is what the layout is, with no window frame
/// and no backdrop. The window render is what he would actually see, glass and all, taken from the
/// composited window. Either one on its own can lie: a tree render cannot show the glass, and a
/// window render of a window that never came up is a black rectangle.
/// </summary>
public static class CaptureMode
{
    private static string _prefix = "";

    public static string? Folder { get; private set; }

    public static bool Requested => Folder != null;

    /// <summary>Reads the capture arguments. Absent arguments mean an ordinary run.</summary>
    public static void Parse(string[] args)
    {
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i].Equals("--capture", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                Folder = args[i + 1];
            else if (args[i].Equals("--capture-prefix", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                _prefix = args[i + 1];
        }
    }

    public static async Task<int> RunAsync(MainWindow window)
    {
        var folder = Folder!;
        Directory.CreateDirectory(folder);

        var handle = WinRT.Interop.WindowNative.GetWindowHandle(window);
        int failed = 0;
        int number = 0;

        // The window is given the size the pages are designed for. A runner's desktop is small,
        // and a page laid out at 1024 wide would be photographed at the wrong width.
        window.CaptureSize(1180, 880);
        await Task.Delay(1500);

        string project, archive, restoreTo;
        try
        {
            var sampleRoot = Path.Combine(Path.GetTempPath(), "pa-capture-sample");
            if (Directory.Exists(sampleRoot)) Directory.Delete(sampleRoot, true);

            project = CaptureSample.Build(sampleRoot);
            archive = Path.Combine(sampleRoot, "Sample.pa.zip");
            restoreTo = Path.Combine(sampleRoot, "restored");

            // A real archive of a real scan, made by the engine itself, so the restore page has
            // something true to summarise.
            await ArchiveEngine.ArchiveAsync(project, archive, 6, true, null, new RunTrace());
            Directory.CreateDirectory(restoreTo);
        }
        catch (Exception ex)
        {
            AppLog.Warn("capture: the sample project could not be made (" + ex.Message + ")");
            return await FinishAsync(folder, 3);
        }

        try
        {
            foreach (var lang in new[] { "ar", "en" })
            {
                window.CaptureLanguage(lang);
                await Task.Delay(500);

                number++;
                failed += await Shot(window, handle, folder, $"{number:D2}-archive-{lang}", async () =>
                {
                    window.CaptureGo(typeof(ArchivePage));
                    await Task.Delay(700);
                    if (window.CurrentPage is ArchivePage page) await page.CaptureLoadAsync(project);
                });

                number++;
                failed += await Shot(window, handle, folder, $"{number:D2}-restore-{lang}", async () =>
                {
                    window.CaptureGo(typeof(RestorePage));
                    await Task.Delay(700);
                    if (window.CurrentPage is RestorePage page) await page.CaptureLoadAsync(archive, restoreTo);
                });

                number++;
                failed += await Shot(window, handle, folder, $"{number:D2}-settings-{lang}", async () =>
                {
                    window.CaptureGo(typeof(SettingsPage));
                    await Task.CompletedTask;
                });
            }
        }
        catch (Exception ex)
        {
            // A pass that stops halfway still has to leave a reason behind and still has to
            // exit, or the workflow waits for a window that will never close.
            AppLog.Warn("capture: the pass stopped early (" + ex.Message + ")");
            failed = Math.Max(failed, 1);
        }

        return await FinishAsync(folder, failed);
    }

    private static async Task<int> FinishAsync(string folder, int failed)
    {
        try
        {
            var pictures = Directory.GetFiles(folder, "*.png");
            AppLog.Info($"capture: {pictures.Length} picture(s) in {folder}, {failed} page(s) failed");
        }
        catch { /* the count is a courtesy, not the result */ }

        try { await AppLog.FlushAsync(); } catch { /* the log is a courtesy here */ }

        // Exit with the count so the workflow can fail the run: a page that could not be drawn is
        // a failed run, not a missing picture.
        try { TrayIcon.Current?.Dispose(); } catch { /* nothing to dispose */ }
        Environment.Exit(failed);
        return failed;
    }

    private static async Task<int> Shot(MainWindow window, IntPtr handle, string folder, string name,
        Func<Task> go, int settle = 1600)
    {
        var tree = Path.Combine(folder, _prefix + name + ".png");
        var glass = Path.Combine(folder, _prefix + name + "-window.png");

        try
        {
            await go();
            await Task.Delay(settle);

            var treeOk = await SaveTreeAsync(window, tree);
            var glassOk = SaveWindow(handle, glass);

            if (!treeOk && !glassOk)
            {
                AppLog.Warn($"capture: {name} was not drawn at all");
                return 1;
            }

            AppLog.Info($"capture: {name} tree={treeOk} window={glassOk}");
            return 0;
        }
        catch (Exception ex)
        {
            AppLog.Warn($"capture: {name} could not be written ({ex.Message})");
            return 1;
        }
    }

    /// <summary>The layout as XAML lays it out. No backdrop, no frame, no shadow.</summary>
    private static async Task<bool> SaveTreeAsync(MainWindow window, string path)
    {
        if (window.Content is not FrameworkElement root) return false;

        var bitmap = new RenderTargetBitmap();
        await bitmap.RenderAsync(root);
        var buffer = await bitmap.GetPixelsAsync();

        var pixels = new byte[(int)buffer.Length];
        using (var reader = DataReader.FromBuffer(buffer))
        {
            reader.ReadBytes(pixels);
        }

        using var stream = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
            (uint)bitmap.PixelWidth, (uint)bitmap.PixelHeight, 96, 96, pixels);
        await encoder.FlushAsync();

        // The bytes are taken out through DataReader rather than a stream conversion, which is
        // the shape that needs no helper package to compile.
        var png = new byte[(int)stream.Size];
        using (var reader = new DataReader(stream.GetInputStreamAt(0)))
        {
            await reader.LoadAsync((uint)stream.Size);
            reader.ReadBytes(png);
        }

        await File.WriteAllBytesAsync(path, png);
        return true;
    }

    /// <summary>
    /// The window as Windows composites it, which is the only way to see the Mica and the acrylic
    /// at all: neither one is part of the XAML tree, so the tree render shows the flat fallbacks.
    /// </summary>
    private static bool SaveWindow(IntPtr handle, string path)
    {
        try
        {
            if (!GetWindowRect(handle, out var rect)) return false;
            int width = rect.Right - rect.Left, height = rect.Bottom - rect.Top;
            if (width <= 0 || height <= 0) return false;

            var screen = GetDC(IntPtr.Zero);
            var memory = CreateCompatibleDC(screen);
            var bitmap = CreateCompatibleBitmap(screen, width, height);
            var previous = SelectObject(memory, bitmap);

            // 2 is PW_RENDERFULLCONTENT: without it a DirectComposition window comes back empty.
            var printed = PrintWindow(handle, memory, 2);

            SelectObject(memory, previous);
            if (printed)
            {
                using var image = System.Drawing.Image.FromHbitmap(bitmap);
                image.Save(path, ImageFormat.Png);
            }

            DeleteObject(bitmap);
            DeleteDC(memory);
            ReleaseDC(IntPtr.Zero, screen);
            return printed;
        }
        catch (Exception ex)
        {
            AppLog.Warn("capture: the window picture failed (" + ex.Message + ")");
            return false;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

    [DllImport("user32.dll")]
    private static extern bool PrintWindow(IntPtr hWnd, IntPtr hdc, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int width, int height);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr obj);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr hdc);
}

using System;
using System.Runtime.InteropServices;
using System.Linq;
using System.IO;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;

namespace MatboHub.Services;

/// <summary>
/// The Hub's own eyes. Started with <c>--capture &lt;folder&gt;</c>, it walks the pages it is
/// judged on, renders each one to a PNG and exits with 0 when every page was written.
///
/// This exists because a green build says nothing about whether a page looks right, and the
/// person who kept finding the broken ones was the one using the app. CI runs it on every
/// build and uploads the pictures, so a layout that is wrong is seen before a tag.
/// </summary>
public static class CaptureMode
{
    /// <summary>The prefix the pictures are written under; empty for the normal pass.</summary>
    private static string _prefix = "";

    /// <summary>The folder from the command line, or null when this is a normal start.</summary>
    public static string? FolderFrom(string[] args)
    {
        // Only a machine the Hub is set up on may render its pages; anywhere else this is a
        // normal start and the argument is ignored.
        if (!BuilderGate.IsUnlocked()) return null;

        var index = Array.FindIndex(args, a => a.Equals("--capture", StringComparison.OrdinalIgnoreCase));
        if (index < 0 || args.Length < index + 2) return null;
        var folder = args[index + 1];
        return string.IsNullOrWhiteSpace(folder) ? null : folder.Trim('"');
    }

    /// <summary>
    /// A prefix for the pictures' names, so a second capture of the same pages in a different
    /// state lands beside the first instead of over it.
    /// </summary>
    private static string PrefixFrom(string[] args)
    {
        var index = Array.FindIndex(args, a => a.Equals("--capture-prefix", StringComparison.OrdinalIgnoreCase));
        return index >= 0 && args.Length > index + 1 ? args[index + 1].Trim('"') : "";
    }

    /// <summary>Only the pages a state can be judged on, for a second pass through the same code.</summary>
    private static bool QuickFrom(string[] args) =>
        args.Any(a => a.Equals("--capture-quick", StringComparison.OrdinalIgnoreCase));

    public static async Task RunAsync(MainWindow window, string folder)
    {
        var args = Environment.GetCommandLineArgs();
        _prefix = PrefixFrom(args);
        var quick = QuickFrom(args);
        var failed = 0;
        try
        {
            Directory.CreateDirectory(folder);
            Log.Info($"Capture: writing the pages to {folder}");

            // The window exists before the web view has finished loading, so this waits for
            // the shared UI rather than deciding on the first instant of the window's life.
            // Without the wait the pass photographs the XAML tree that has just been hidden,
            // and every page comes out as one flat colour.
            if (SharedUi.Available) await SharedUi.WaitUpAsync(25);

            // With the shared UI the pages live in the web view, so the pass photographs the
            // web view instead of the XAML tree. A page that cannot be drawn fails the run
            // here rather than shipping a build nobody has looked at.
            if (SharedUi.IsUp)
            {
                failed += await SharedUiPassAsync(window, folder);
                Log.Info($"Capture: shared UI pass done, {failed} page(s) failed");
                // The count has to reach the runner: this path used to return without an exit
                // code, so nine failed pages were reported as a green step.
                Environment.Exit(failed == 0 ? 0 : 2);
                return;
            }

            // A build that ships the shared UI but could not start it must not be photographed
            // as if the old Hub were the answer: that would be a green run and a blank window.
            if (SharedUi.Available)
            {
                Log.Warn("Capture: the shared UI is in this build but did not start, so the run fails here");
                failed++;
                return;
            }

            // The size a window opens at on a desktop, then a narrow one where the columns drop.
            window.CaptureSize(1440, 960);
            await SettleAsync(3200);

            failed += await ShotAsync(window, folder, "01-home", () => window.CaptureNavigate("home"));

            // His own round trip, at the same window size as the picture above: Home as it first
            // draws, then Home again after going into an app page and coming back. The two are
            // taken at one width with the same records loaded, so if they differ, the trip did it.
            failed += await ShotAsync(window, folder, "01d-home-return", () =>
            {
                window.CaptureOpenApp("project-archiver");
                window.CaptureNavigate("home");
            });

            // The motion sample: the whole loop in one take, at the size a person uses, so what
            // he watches is the movement and not the window.
            window.CaptureSize(1180, 820);
            await SettleAsync(900);
            failed += await ClipAsync(window, folder, "clip-01-loop", i =>
            {
                // The pointer arrives on a card and the card answers, then the press lands and
                // the card opens: the same press he would make, not a state drawn for the camera.
                if (i == 8) Pointer(window, 240, 560);
                if (i == 26) Press(down: true);
                if (i == 30) Press(down: false);
                if (i == 34) Pointer(window, 900, 240);
                if (i == 78) window.CaptureNavigate("apps");
                if (i == 122) window.CaptureOpenApp("project-archiver");
                if (i == 166) window.CaptureNavigate("home");
            }, frames: 200, intervalMs: 33);

            // The card becoming the page, in one take: the real card is pressed, the frame takes
            // it, and the page's hero picks it up. Slowed like everything else, so the move is
            // watched rather than missed.
            failed += await ClipAsync(window, folder, "clip-02-morph", i =>
            {
                if (i == 6) Pointer(window, 240, 560);
                if (i == 12)
                {
                    // The intro is held back for this take: the card becoming the page is the
                    // thing being photographed, and the intro would cover it.
                    window.CaptureSuppressIntro();
                    window.CaptureOpenAppFromCard("project-archiver");
                }
                if (i == 96) window.CaptureNavigate("home");
            }, frames: 150, intervalMs: 33);

            // The three faces of the card action, in one picture.
            window.CaptureFaces();
            failed += await ShotAsync(window, folder, "19-faces", () => { }, 700);
            window.CaptureClearFaces();

            // The card ground, flat against lifted, in one picture: the two answers to the one
            // question left open about the card.
            window.CaptureGrounds();
            failed += await ShotAsync(window, folder, "20-grounds", () => { }, 700);
            window.CaptureClearGrounds();

            // The card's field filled by the app's own icon, bleeding past the card's edge, on
            // all four apps at once: the worst case, not the best one.
            window.CaptureArt();
            failed += await ShotAsync(window, folder, "21-art", () => { }, 2200);
            window.CaptureClearArt();

            // The Today shape, on every app at once, at the size it is really drawn.
            window.CaptureToday();
            failed += await ShotAsync(window, folder, "23-today", () => { }, 2200);
            window.CaptureClearArt();

            // Both card types in one picture: the wide card with its words on the art, and a
            // row of cards with a section header above them.
            window.CaptureBoth();
            failed += await ShotAsync(window, folder, "24-both", () => { }, 2400);
            window.CaptureClearArt();

            // A short pass: the pages whose motion is the whole question, and nothing else.
            if (quick)
            {
                failed += await ShotAsync(window, folder, "02-apps", () => window.CaptureNavigate("apps"));
                failed += await ShotAsync(window, folder, "08-updates", () => window.CaptureNavigate("updates"));
                Log.Info($"Capture: short pass done, {failed} page(s) failed");
                Environment.Exit(failed == 0 ? 0 : 2);
            }

            // One card picture, not three: the shelf treatment is the one the Hub ships, so the
            // plate and window photographs were the same page twice more with nothing to choose.
            failed += await ShotAsync(window, folder, "01a-home-cards", () =>
            {
                window.CaptureNavigate("apps");
                window.CaptureNavigate("home");
            });

            failed += await ShotAsync(window, folder, "02-apps", () => window.CaptureNavigate("apps"));
            failed += await ShotAsync(window, folder, "03-app-project-archiver",
                () => window.CaptureOpenApp("project-archiver"));
            failed += await ShotAsync(window, folder, "04-builder", () => window.CaptureNavigate("builder"));

            // The same page on a machine with no SDK, which is the only honest way to show the
            // install button: the path is stripped of every dotnet folder, so the app really does
            // fail to find one and takes its own no-SDK branch.
            var pathBefore = Environment.GetEnvironmentVariable("PATH") ?? "";
            try
            {
                var stripped = string.Join(';', pathBefore
                    .Split(';', StringSplitOptions.RemoveEmptyEntries)
                    .Where(part => !part.Contains("dotnet", StringComparison.OrdinalIgnoreCase)));

                Environment.SetEnvironmentVariable("PATH", stripped);
                // Away and back: the page reads the toolchain when it loads, and navigating to
                // the page it is already on is a no-op, so the second visit is the one that
                // really takes the no-SDK branch.
                failed += await ShotAsync(window, folder, "09-builder-no-sdk", () =>
                {
                    window.CaptureNavigate("updates");
                    window.CaptureNavigate("builder");
                });
            }
            finally
            {
                Environment.SetEnvironmentVariable("PATH", pathBefore);
            }

            // The Updates page carries the catalog trust line: which catalog is in use, and how
            // far it can be trusted. It is a page of its own, so it gets its own picture.
            failed += await ShotAsync(window, folder, "08-updates", () => window.CaptureNavigate("updates"));
                failed += await ShotAsync(window, folder, "25-whatsnew", () => window.CaptureNavigate("whatsnew"));

            // The same page with a transfer actually running. The bytes come from a source on
            // this machine that serves them slowly: the app's own engine opens the sockets,
            // plans the parts, measures the speed and works out the time left, so every number
            // in these pictures is the shipping code's own.
            failed += await TransferShotsAsync(window, folder);

            // The same transfer, seen where it was started: a tile on Apps and a card on Home
            // both carry the strip now, because pressing Install there installs in place.
            failed += await CardInstallShotsAsync(window, folder);

            window.CaptureSize(960, 820);
            await SettleAsync(1200);

            failed += await ShotAsync(window, folder, "05-home-narrow", () => window.CaptureNavigate("home"));

            failed += await ShotAsync(window, folder, "06-app-narrow",
                () => window.CaptureOpenApp("project-archiver"));
            failed += await ShotAsync(window, folder, "07-builder-narrow", () => window.CaptureNavigate("builder"));
            // The window at the widths a person actually gives it, so the layout can be seen
            // holding - or breaking - rather than argued about.
            foreach (var width in new[] { 1200, 1000, 880, 760, 640 })
            {
                var w = width;
                failed += await ShotAsync(window, folder, $"16-home-w{w}", () =>
                {
                    window.CaptureSize(w, 900);
                    window.CaptureNavigate("apps");
                    window.CaptureNavigate("home");
                });
            }

            foreach (var width in new[] { 880, 760 })
            {
                var w = width;
                failed += await ShotAsync(window, folder, $"17-app-w{w}", () =>
                {
                    window.CaptureSize(w, 900);
                    window.CaptureOpenApp("project-archiver");
                });
            }

            // The floor the window holds: 860x600 logical is the smallest size the Hub allows,
            // and a picture at exactly that size is the only proof the layout is fitted there
            // rather than argued to be.
            failed += await ShotAsync(window, folder, "18-home-min", () =>
            {
                window.CaptureSize(860, 600);
                window.CaptureNavigate("apps");
                window.CaptureNavigate("home");
            });

            failed += await ShotAsync(window, folder, "18a-app-min", () =>
            {
                window.CaptureSize(860, 600);
                window.CaptureOpenApp("project-archiver");
            });

            // The pictures the repo page uses. The same four pages, rendered at twice their
            // layout size, because a page shown large on a dense screen has to come from 2x
            // pixels. Named apart from the review shots so one set cannot be mistaken for the
            // other, and taken last so they carry the same build as everything above.
            // The review shots above leave a cancelled transfer on the Updates page. Nobody opens
            // the Hub to find one, so it is let go the way the app lets go of a finished one.
            for (var waited = 0; waited < 20000 && TransferService.Busy; waited += 250) await Task.Delay(250);
            TransferService.Clear();

            window.CaptureSize(1440, 960);
            await SettleAsync(1600);
            failed += await DocShotAsync(window, folder, "docs-01-home", () => window.CaptureNavigate("home"));
            failed += await DocShotAsync(window, folder, "docs-02-app",
                () => window.CaptureOpenApp("project-archiver"), 2800);
            failed += await DocShotAsync(window, folder, "docs-03-apps", () => window.CaptureNavigate("apps"));
            failed += await DocShotAsync(window, folder, "docs-04-updates", () => window.CaptureNavigate("updates"));

            // The Arabic interface, at the width a desktop uses and at a narrow one. It wears a
            // different family with its own metrics, so the headings, the line height and the
            // wrapping have to be looked at in the language that wears it, not inferred from
            // the English pages.
            Localization.Set(HubLanguage.Arabic);
            window.CaptureSize(1440, 960);
            await SettleAsync(1200);
            failed += await ShotAsync(window, folder, "26-ar-home", () => window.CaptureNavigate("home"));
            failed += await ShotAsync(window, folder, "27-ar-app",
                () => window.CaptureOpenApp("project-archiver"), 2800);
            failed += await ShotAsync(window, folder, "28-ar-apps", () => window.CaptureNavigate("apps"));
            failed += await ShotAsync(window, folder, "29-ar-whatsnew", () => window.CaptureNavigate("whatsnew"));

            window.CaptureSize(760, 900);
            await SettleAsync(900);
            failed += await ShotAsync(window, folder, "30-ar-home-narrow", () => window.CaptureNavigate("home"));
            failed += await ShotAsync(window, folder, "31-ar-app-narrow",
                () => window.CaptureOpenApp("project-archiver"), 2800);

            Localization.Set(HubLanguage.English);
            window.CaptureSize(1440, 960);
            await SettleAsync(600);

            // The same pages in the light palette. The theme is chosen the way the page chooses
            // it, so these are the real pages wearing the real colours, at a desktop width and at
            // a narrow one: a name that fits in one palette and not the other shows up here.
            var light = ThemeStore.Choose(SettingsStore.Load(), ThemeStore.Light, "", "");
            window.ApplyTheme(light);
            await SettleAsync(900);

            failed += await ShotAsync(window, folder, "32-light-home", () => window.CaptureNavigate("home"));
            failed += await ShotAsync(window, folder, "33-light-app",
                () => window.CaptureOpenApp("project-archiver"), 2800);
            failed += await ShotAsync(window, folder, "34-light-apps", () => window.CaptureNavigate("apps"));
            failed += await ShotAsync(window, folder, "35-light-updates", () => window.CaptureNavigate("updates"));
            failed += await ShotAsync(window, folder, "36-light-whatsnew", () => window.CaptureNavigate("whatsnew"));

            window.CaptureSize(760, 900);
            await SettleAsync(900);
            failed += await ShotAsync(window, folder, "37-light-home-narrow", () => window.CaptureNavigate("home"));
            failed += await ShotAsync(window, folder, "38-light-app-narrow",
                () => window.CaptureOpenApp("project-archiver"), 2800);

            window.ApplyTheme(ThemeStore.Choose(SettingsStore.Load(), ThemeStore.Dark, "", ""));
            window.CaptureSize(1440, 960);
            await SettleAsync(600);

            // The page he chooses the colours on, taken last on purpose: it is the page that has
            // been killing the process, and a page that dies must not take the rest of the
            // pictures down with it.
            failed += await ShotAsync(window, folder, "39-themes", () => window.CaptureNavigate("themes"));


        }
        catch (Exception ex)
        {
            failed++;
            Log.Warn($"Capture: stopped early ({ex.Message})");
        }

        Log.Info($"Capture: done, {failed} page(s) failed");
        Environment.Exit(failed == 0 ? 0 : 2);
    }

    /// <summary>
    /// A short clip of one move, recorded from the real window rather than drawn: frames are
    /// taken as fast as the renderer hands them over while the move runs, and the moment each
    /// one was taken is written beside it, so the clip can be assembled at the speed it
    /// actually happened and a slowed pass can be made from the same frames.
    /// </summary>
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out ScreenPoint point);

    [DllImport("user32.dll")]
    private static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);

    [StructLayout(LayoutKind.Sequential)]
    private struct ScreenPoint
    {
        public int X;
        public int Y;
    }

    private const uint LeftDown = 0x0002;
    private const uint LeftUp = 0x0004;

    /// <summary>
    /// Puts the real pointer on a point inside the window, so the card answers the pointer it
    /// would answer for him rather than a state drawn for the camera. A point in the window's
    /// own coordinates becomes a screen point through the window's position and the scale the
    /// screen is running at.
    /// </summary>
    private static void Pointer(MainWindow window, double x, double y)
    {
        try
        {
            var at = window.AppWindow.Position;
            var scale = window.UiScale;
            SetCursorPos(at.X + (int)Math.Round(x * scale), at.Y + (int)Math.Round(y * scale));
        }
        catch (Exception ex)
        {
            Log.Warn($"Capture: the pointer could not be moved ({ex.Message})");
        }
    }

    /// <summary>The real left button, down or up, on whatever the pointer is over.</summary>
    private static void Press(bool down)
    {
        try
        {
            mouse_event(down ? LeftDown : LeftUp, 0, 0, 0, UIntPtr.Zero);
        }
        catch (Exception ex)
        {
            Log.Warn($"Capture: the press could not be sent ({ex.Message})");
        }
    }

    private static async Task<int> ClipAsync(MainWindow window, string folder, string name,
        Action<int> at, int frames = 90, int intervalMs = 33)
    {
        try
        {
            // The frames are written beside the stills rather than in a folder: the artifact
            // upload takes the top level of the capture folder, and a clip in a subfolder is a
            // clip nobody ever sees.
            var target = await StorageFolder.GetFolderFromPathAsync(folder);
            var stamps = new System.Text.StringBuilder();

            for (var i = 0; i < frames; i++)
            {
                // The caller decides what happens on which frame, so a clip can hold a page
                // long enough to read, then move, then hold the next one.
                at(i);

                var started = DateTimeOffset.UtcNow;
                var bitmap = new RenderTargetBitmap();
                await bitmap.RenderAsync(window.CaptureRoot);
                var buffer = await bitmap.GetPixelsAsync();

                var pixels = new byte[(int)buffer.Length];
                using (var reader = DataReader.FromBuffer(buffer))
                {
                    reader.ReadBytes(pixels);
                }

                var file = await target.CreateFileAsync(_prefix + name + $"-f{i:0000}.png", CreationCollisionOption.ReplaceExisting);
                using (var stream = await file.OpenAsync(FileAccessMode.ReadWrite))
                {
                    var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
                    encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
                        (uint)bitmap.PixelWidth, (uint)bitmap.PixelHeight, 96, 96, pixels);
                    await encoder.FlushAsync();
                }

                GetCursorPos(out var cursor);
                stamps.AppendLine($"{i}\t{(int)(DateTimeOffset.UtcNow - started).TotalMilliseconds}\t{cursor.X}\t{cursor.Y}");
                var spent = (int)(DateTimeOffset.UtcNow - started).TotalMilliseconds;
                var wait = intervalMs - spent;
                if (wait > 0) await Task.Delay(wait);
            }

            var stampFile = await target.CreateFileAsync(_prefix + name + "-frames.txt", CreationCollisionOption.ReplaceExisting);
            await FileIO.WriteTextAsync(stampFile, stamps.ToString());

            Log.Info($"Capture: {_prefix}{name} {frames} frames");
            return 0;
        }
        catch (Exception ex)
        {
            Log.Warn($"Capture: clip {name} could not be written ({ex.Message})");
            return 1;
        }
    }

    /// <summary>
    /// One picture for the repo page, rendered at twice the layout size. The renderer will draw
    /// the tree at the size it is asked for, so the text and the icons come out at 2x rather than
    /// being stretched afterwards.
    /// </summary>
    private static async Task<int> DocShotAsync(MainWindow window, string folder, string name, Action go, int settle = 2200)
    {
        try
        {
            go();
            await SettleAsync(settle);

            const int scale = 2;
            var width = (int)Math.Round(window.CaptureRoot.ActualWidth * scale);
            var height = (int)Math.Round(window.CaptureRoot.ActualHeight * scale);

            var bitmap = new RenderTargetBitmap();
            await bitmap.RenderAsync(window.CaptureRoot, width, height);
            var buffer = await bitmap.GetPixelsAsync();

            var pixels = new byte[(int)buffer.Length];
            using (var reader = DataReader.FromBuffer(buffer))
            {
                reader.ReadBytes(pixels);
            }

            var target = await StorageFolder.GetFolderFromPathAsync(folder);
            var file = await target.CreateFileAsync(_prefix + name + ".png", CreationCollisionOption.ReplaceExisting);
            using (var stream = await file.OpenAsync(FileAccessMode.ReadWrite))
            {
                var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
                encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
                    (uint)bitmap.PixelWidth, (uint)bitmap.PixelHeight, 96, 96, pixels);
                await encoder.FlushAsync();
            }

            Log.Info($"Capture: {_prefix}{name}.png {bitmap.PixelWidth}x{bitmap.PixelHeight}");
            return 0;
        }
        catch (Exception ex)
        {
            Log.Warn($"Capture: {name} could not be written ({ex.Message})");
            return 1;
        }
    }

    /// <summary>
    /// The shared UI's own pages, in the two languages and on a light palette. Same names the
    /// XAML pass uses, so a release's pictures are read the same way whatever drew them.
    /// </summary>
    private static async Task<int> SharedUiPassAsync(MainWindow window, string folder)
    {
        // motion=off: a picture is of the page, not of its first frame. A web view that is not
        // in front can have its animation frames held back, and a page caught at the start of
        // its arrival is a blank picture of a page that works.
        var pages = new (string Name, string Url)[]
        {
            ("01-home", "index.html?motion=off#home"),
            ("02-apps", "index.html?motion=off#apps"),
            ("03-app", "index.html?motion=off#detail/transfer"),
            ("04-updates", "index.html?motion=off#updates"),
            ("05-themes", "index.html?motion=off#themes"),
            ("06-settings", "index.html?motion=off#settings"),
            ("07-home-ar", "index.html?motion=off&lang=ar#home"),
            ("08-home-paper", "index.html?motion=off&palette=paper#home"),
            ("09-apps-ar", "index.html?motion=off&lang=ar#apps")
        };

        var failed = 0;
        foreach (var page in pages)
        {
            var path = Path.Combine(folder, _prefix + page.Name + ".png");
            if (!await SharedUi.CaptureAsync(page.Url, path)) failed++;
        }

        return failed;
    }

    private static async Task<int> ShotAsync(MainWindow window, string folder, string name, Action go, int settle = 2200)
    {
        try
        {
            go();

            // Long enough for the page's own work: the reveal, the pictures that come off the
            // network, and the layout passes that follow them. A page caught mid-reveal would
            // be a picture of an animation, not of the page. A transfer is timed by the clock,
            // so its pictures settle for less.
            await SettleAsync(settle);

            var bitmap = new RenderTargetBitmap();
            await bitmap.RenderAsync(window.CaptureRoot);
            var buffer = await bitmap.GetPixelsAsync();

            // Read through DataReader rather than an IBuffer extension: this is the shape that
            // compiles against the WinRT projection without a helper package.
            var pixels = new byte[(int)buffer.Length];
            using (var reader = DataReader.FromBuffer(buffer))
            {
                reader.ReadBytes(pixels);
            }

            var target = await StorageFolder.GetFolderFromPathAsync(folder);
            var file = await target.CreateFileAsync(_prefix + name + ".png", CreationCollisionOption.ReplaceExisting);
            using (var stream = await file.OpenAsync(FileAccessMode.ReadWrite))
            {
                var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
                encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
                    (uint)bitmap.PixelWidth, (uint)bitmap.PixelHeight, 96, 96, pixels);
                await encoder.FlushAsync();
            }

            Log.Info($"Capture: {_prefix}{name}.png {bitmap.PixelWidth}x{bitmap.PixelHeight}");
            return 0;
        }
        catch (Exception ex)
        {
            Log.Warn($"Capture: {name} could not be written ({ex.Message})");

            // A page that fails to draw has to say why in the artifact, or the only thing the
            // next person has is a missing file and a guess.
            try
            {
                var target = await StorageFolder.GetFolderFromPathAsync(folder);
                var file = await target.CreateFileAsync(_prefix + name + "-error.txt", CreationCollisionOption.ReplaceExisting);
                await FileIO.WriteTextAsync(file, $"{name}: {ex.GetType().Name}: {ex.Message}{Environment.NewLine}{ex.StackTrace}");
            }
            catch (Exception writeFailed)
            {
                Log.Warn($"Capture: and the reason could not be written either ({writeFailed.Message})");
            }

            return 1;
        }
    }

    /// <summary>
    /// Four pictures of one real transfer: early, near the end, after cancel, and the moment a
    /// cancel arrives too late to stop it. The wire is slowed here and nowhere else.
    /// </summary>
    private static async Task<int> TransferShotsAsync(MainWindow window, string folder)
    {
        var failed = 0;
        var total = 24L * 1024 * 1024;

        using var source = CaptureSource.Start(total, 2 * 1024 * 1024);

        var release = new Models.ReleaseInfo { Version = "0.1.41", Tag = "matbo-hub-v0.1.41" };
        var asset = new Models.ReleaseAsset
        {
            Name = "MatboHub-Setup-0.1.41.exe",
            DownloadUrl = source.Url,
            Size = total,
            Digest = "sha256:" + source.Sha256
        };

        var temp = Path.Combine(Path.GetTempPath(), "matbohub-capture-transfer");
        try { if (Directory.Exists(temp)) Directory.Delete(temp, true); } catch { }

        window.CaptureNavigate("updates");
        await SettleAsync(1200);

        _ = TransferService.StartAsync("matbo-hub", "MatboHub", "0.1.41", release, asset, temp);

        // Early: a few seconds in.
        await Task.Delay(1500);
        failed += await ShotAsync(window, folder, "10-updates-transfer", () => { }, 500);

        // The tray's own words while it runs, read off the icon itself, so the text in the
        // report is the string the app is holding rather than a description of it.
        try
        {
            var words = App.Tray?.Tooltip ?? "(the tray icon is not there)";
            File.WriteAllText(Path.Combine(folder, "tray-words.txt"),
                $"while downloading: {words}{Environment.NewLine}");
            Log.Info($"Capture: the tray says \"{words}\" while a transfer runs");
        }
        catch (Exception ex)
        {
            Log.Warn($"Capture: the tray words could not be written ({ex.Message})");
        }

        // Near the end: long enough that the time left is a handful of seconds.
        await Task.Delay(6000);
        failed += await ShotAsync(window, folder, "11-updates-transfer-late", () => { }, 500);

        // Cancel pressed, and the outcome kept on the page.
        window.CapturePressCancel();
        await Task.Delay(900);
        failed += await ShotAsync(window, folder, "12-updates-transfer-cancelled", () => { }, 400);

        // A cancel that arrives after the file landed and the install began. This one runs all
        // the way through, so the file really is downloaded when the step is named - the same
        // step the app page names once the installer takes the file - and the cancel is refused.
        var second = Path.Combine(Path.GetTempPath(), "matbohub-capture-transfer-2");
        try { if (Directory.Exists(second)) Directory.Delete(second, true); } catch { }

        // The cancelled transfer lets go of the machine on its own thread; until it does, a new
        // one is refused as a second writer, so it is asked again rather than assumed.
        for (var tries = 0; tries < 20 && TransferService.Current is not { Running: true }; tries++)
        {
            _ = TransferService.StartAsync("matbo-hub", "MatboHub", "0.1.41", release, asset, second);
            if (TransferService.Current is not { Running: true }) await Task.Delay(250);
        }

        for (var waited = 0; waited < 30000 && TransferService.Current is { Running: true }; waited += 300)
        {
            await Task.Delay(300);
        }

        TransferService.Mark(TransferStage.Installing);

        // The page draws the new step first, then the click lands on the button that was there
        // a moment ago - the only way this state is ever met.
        await SettleAsync(500);
        window.CapturePressCancel();
        failed += await ShotAsync(window, folder, "13-updates-transfer-toolate", () => { }, 500);

        return failed;
    }

    /// <summary>
    /// One app coming down, seen on the two pages that carry its card. The transfer is the same
    /// real one: a source on this machine, the app's own engine, the app's own numbers.
    /// </summary>
    private static async Task<int> CardInstallShotsAsync(MainWindow window, string folder)
    {
        var failed = 0;
        var total = 24L * 1024 * 1024;

        var entry = Models.AppRegistry.All.FirstOrDefault(e => e.Id == "project-archiver");
        if (entry is null)
        {
            Log.Warn("Capture: project-archiver is not in the registry, the card install pictures are skipped");
            return 1;
        }

        using var source = CaptureSource.Start(total, 2 * 1024 * 1024);

        var release = new Models.ReleaseInfo { Version = "0.1.41", Tag = "project-archiver-v0.1.41" };
        var asset = new Models.ReleaseAsset
        {
            Name = "project-archiver-win-x64-0.1.41.zip",
            DownloadUrl = source.Url,
            Size = total,
            Digest = "sha256:" + source.Sha256
        };

        var temp = Path.Combine(Path.GetTempPath(), "matbohub-capture-card");
        try { if (Directory.Exists(temp)) Directory.Delete(temp, true); } catch { }

        _ = TransferService.StartAsync(entry.Id, entry.Name, "0.1.41", release, asset, temp);
        await Task.Delay(2000);

        failed += await ShotAsync(window, folder, "14-apps-tile-install", () => window.CaptureNavigate("apps"), 900);
        failed += await ShotAsync(window, folder, "15-home-card-install", () => window.CaptureNavigate("home"), 900);

        TransferService.Cancel();
        await Task.Delay(400);
        return failed;
    }

    /// <summary>
    /// Waits for the page to finish moving, then for the frame to be drawn. The delay is the
    /// point: the reveals and the pictures both land after the navigation returns.
    /// </summary>
    private static async Task SettleAsync(int milliseconds)
    {
        await Task.Delay(milliseconds);
        try
        {
            App.Main?.CaptureRoot.UpdateLayout();
        }
        catch
        {
            // A layout pass that cannot run here changes nothing: the render reads the tree.
        }
    }
}

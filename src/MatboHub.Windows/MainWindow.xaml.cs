using System;
using System.Linq;
using Matbo.Design;
using System.IO;
using MatboHub.Pages;
using MatboHub.Services;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics;
using Microsoft.UI.Text;

namespace MatboHub;

public sealed partial class MainWindow : Window
{
    private bool _started;

    public MainWindow()
    {
        InitializeComponent();
        Log.Info("MainWindow: XAML loaded");

        TrySetBackdrop();
        TryExtendTitleBar();
        HookMinimumSize();
        ResizeAndIcon();
        SetTitleBarLogo();

        Activated += OnFirstActivated;
        Closed += OnClosed;

        // X does not end the Hub. The window goes away, the process stays, the checks keep
        // running, and Exit on the tray icon is the only thing that really stops it.
        AppWindow.Closing += (_, args) =>
        {
            if (App.Quitting) return;

            args.Cancel = true;
            SaveWindowSize();

            try
            {
                AppWindow.Hide();
                AutoUpdate.NoteWindow(false);
                Log.Info("Window: closed to the tray, still running");
            }
            catch (Exception ex)
            {
                Log.Warn($"Window: could not hide to the tray ({ex.Message})");
                App.Quitting = true;
                App.Shutdown();
            }
        };

        // The Builder is his own tool. On a machine that never carried Hub history before
        // this version the row is absent rather than greyed out. See Services/BuilderGate.cs.
        BuilderNav.Visibility = BuilderGate.IsUnlocked() ? Visibility.Visible : Visibility.Collapsed;

        // The frame's own transition is switched off: the Hub draws one transition of its own
        // on every page (Motion.PageIn), so a page cannot arrive with two moves at once and the
        // direction is decided by where he is going rather than by the frame's default.
        try
        {
            ContentFrame.ContentTransitions = null;
        }
        catch (Exception ex)
        {
            Log.Warn($"Window: page transitions could not be cleared ({ex.Message})");
        }

        ContentFrame.Navigated += (_, e) =>
        {
            UpdateRail();

            // Every page lands the same way: one transition, and its direction says whether he
            // went deeper or came back. A language switch rebuilds the page in place and gets
            // the same move without a second code path.
            if (e.Content is FrameworkElement page)
            {
                var depth = DepthOf(page.GetType());
                Motion.PageIn(page, depth >= _depth);
                if (page is Pages.AppDetailPage && _depth < 2) PlayAppIntro(e.Parameter as string);
                _depth = depth;
            }
        };
        // The shared UI, if this build ships one. The XAML tree is hidden before the web view
        // starts, so the window never flashes the old UI on its way to the new one; a start that
        // fails puts the XAML Hub back and the reason goes to the log.
        if (SharedUi.Available) _ = StartSharedUiAsync();

        Localization.Changed += (_, _) => OnLanguageChanged();
        App.Updates.StateChanged += (_, _) => DispatcherQueue.TryEnqueue(UpdateCheckState);
        App.Updates.StateChanged += (_, _) => DispatcherQueue.TryEnqueue(UpdateRestartNote);
        RootGrid.Loaded += (_, _) =>
        {
            UpdateRestartNote();
            PlayStartIntro();
        };
        ApplyLanguage();

        // The first page is put in here, not from Activated. On his machine a copy started by the
        // update launcher created and activated the window without ever reporting Activated, and
        // the window sat there as an empty shell until a click on the rail navigated by hand.
        try
        {
            // The budget a frame has is the panel's own rate, read from the window's display here,
        // where the window handle exists.
        PerfProbe.ReadRefreshRate(WinRT.Interop.WindowNative.GetWindowHandle(this));

        Navigate("home");
            Log.Info("MainWindow: first page navigated");
        }
        catch (Exception ex)
        {
            Log.Fatal("The first page could not be shown", ex);
        }

        // And if the frame is still empty once the tree is up, fill it rather than leave a blank window.
        RootGrid.Loaded += (_, _) =>
        {
            if (ContentFrame.CurrentSourcePageType is not null) return;

            Log.Warn("MainWindow: the frame was still empty after load, navigating home");
            try
            {
                Navigate("home");
            }
            catch (Exception ex)
            {
                Log.Fatal("The first page could not be shown on load", ex);
            }
        };

        // The automatic updater only restarts the Hub while the window is out of the way. This
        // Window type has Activated and no Deactivated event, so it is this one that counts:
        // every activation restarts the clock, and a quiet window is one he has not touched for
        // a while. Nothing is read from the args, so no type is assumed.
        Activated += (_, _) => AutoUpdate.NoteWindow(true);

        // Whether the window is in front, for things that should only move while someone can
        // see them (the Home carousel).
        Activated += (_, a) =>
        {
            var front = a.WindowActivationState != WindowActivationState.Deactivated;
            if (front == IsForeground) return;
            IsForeground = front;
            ForegroundChanged?.Invoke(this, EventArgs.Empty);
        };

        Log.Info("MainWindow: ready");
    }

    private bool _foregroundArmed;

    public bool IsForeground { get; private set; } = true;

    public event EventHandler? ForegroundChanged;

    private void OnFirstActivated(object sender, WindowActivatedEventArgs args)
    {
        if (_started)
        {
            // Brought forward again: check if the last good one is older than a minute. The
            // service refuses while it is backing off, so this cannot turn into a burst.
            if (!_foregroundArmed) return;

            var last = App.Updates.LastGoodCheck;
            if (last is null || DateTimeOffset.Now - last.Value > TimeSpan.FromMinutes(1))
            {
                _ = App.Updates.CheckAsync();
            }

            return;
        }

        _started = true;
        _foregroundArmed = true;
        AutoUpdate.NoteWindow(true);
        Log.Info("MainWindow: activated");

        if (ContentFrame.CurrentSourcePageType is null)
        {
            Log.Warn("MainWindow: the frame was empty when the window was activated, navigating again");
            try
            {
                Navigate("home");
            }
            catch (Exception ex)
            {
                Log.Fatal("The first page could not be shown", ex);
            }
        }
    }

    public void ShowSettings() => Navigate("settings");

    /// <summary>
    /// Hands the window to the shared UI. Everything the XAML tree draws is hidden, not removed:
    /// a web view that cannot start (no runtime, no ui folder) leaves the Hub exactly as it was.
    /// </summary>
    private async System.Threading.Tasks.Task StartSharedUiAsync()
    {
        HideXamlUi();

        if (await SharedUi.AttachAsync(SharedUiView, this))
        {
            SharedUiView.Visibility = Visibility.Visible;
            Log.Info("MainWindow: the shared UI is up");
            return;
        }

        ShowXamlUi();
        Log.Warn("MainWindow: the shared UI did not start, keeping the XAML Hub");
    }

    private void HideXamlUi()
    {
        foreach (var child in RootGrid.Children)
        {
            if (!ReferenceEquals(child, SharedUiView)) child.Visibility = Visibility.Collapsed;
        }
    }

    private void ShowXamlUi()
    {
        foreach (var child in RootGrid.Children)
        {
            if (!ReferenceEquals(child, SharedUiView)) child.Visibility = Visibility.Visible;
        }

        SharedUiView.Visibility = Visibility.Collapsed;
    }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        SaveWindowSize();
        Log.Info("MainWindow: closed");
        // A build that is still running is stopped with its whole process tree, so it does not
        // go on writing into the project after the Hub is gone.
        BuildLock.RequestStop();
        App.Shutdown();
    }

    /// <summary>The size is remembered on close, and only when it is a real window size.</summary>
    private void SaveWindowSize()
    {
        try
        {
            var settings = SettingsStore.Load();
            if (AppWindow.Presenter is OverlappedPresenter presenter)
            {
                settings.WindowMaximized = presenter.State == OverlappedPresenterState.Maximized;

                if (presenter.State == OverlappedPresenterState.Restored)
                {
                    settings.WindowWidth = AppWindow.Size.Width;
                    settings.WindowHeight = AppWindow.Size.Height;
                }
            }

            SettingsStore.Save(settings);
            Log.Info($"Window: remembered {settings.WindowWidth}x{settings.WindowHeight}, maximized={settings.WindowMaximized}");
        }
        catch (Exception ex)
        {
            Log.Warn($"Window: the size could not be saved ({ex.Message})");
        }
    }

    /// <summary>
    /// The page wears the Hub's own background, always, and the window is never translucent.
    /// The design is one fixed dark page - #202020 behind #E8E6E3 text - so borrowing Windows'
    /// theme or a Mica backdrop means the app changes colour on somebody else's desktop, and
    /// means a window whose background is painted by the compositor instead of by the app. That
    /// second one is why the build machine's pictures came out with nothing behind the text:
    /// a render of a translucent window has no background in it at all.
    /// </summary>
    private void TrySetBackdrop()
    {
        try
        {
            SystemBackdrop = null;
            ThemeStore.Apply(SettingsStore.Load());
            RootGrid.RequestedTheme = Palette.IsLight ? ElementTheme.Light : ElementTheme.Dark;
            RootGrid.Background = new SolidColorBrush(Palette.Bg);
            Log.Info("Backdrop: the Hub's own page, " + Palette.Id);
        }
        catch (Exception ex)
        {
            Log.Warn($"Backdrop: the page background failed: {ex.Message}");
        }
    }

    private void TryExtendTitleBar()
    {
        try
        {
            ExtendsContentIntoTitleBar = true;
            SetTitleBar(AppTitleBar);

            // The window is dark on every machine now, so the system's own caption buttons
            // cannot be left to guess from the desktop's theme.
            var bar = AppWindow.TitleBar;
            bar.ButtonForegroundColor = Palette.Text;
            bar.ButtonHoverForegroundColor = Palette.Text;
            bar.ButtonHoverBackgroundColor = Palette.Hover;
            bar.ButtonPressedForegroundColor = Palette.Text;
            bar.ButtonPressedBackgroundColor = Palette.Pressed;
            bar.ButtonInactiveForegroundColor = Palette.TextDim;

            Log.Info("Title bar: extended");
        }
        catch (Exception ex)
        {
            Log.Warn($"Title bar: could not extend ({ex.Message})");
        }
    }

    /// <summary>
    /// The title bar carries the real logo when the icon files are there, and the Segoe
    /// glyph when they are not, so a build missing an asset still looks deliberate rather
    /// than empty.
    /// </summary>
    private void SetTitleBarLogo()
    {
        try
        {
            var scale = Content?.XamlRoot?.RasterizationScale ?? 1.0;
            var file = scale >= 1.5 ? "hub-48.png" : "hub-32.png";
            var path = Path.Combine(AppContext.BaseDirectory, "Assets", file);

            if (!File.Exists(path))
            {
                path = Path.Combine(AppContext.BaseDirectory, "Assets", "hub-32.png");
                if (!File.Exists(path))
                {
                    Log.Info("Title bar: no logo file, keeping the glyph");
                    return;
                }
            }

            AppLogo.Source = new BitmapImage(new Uri(path));
            AppLogo.Visibility = Visibility.Visible;
            AppLogoGlyph.Visibility = Visibility.Collapsed;
            Log.Info($"Title bar: logo from {Path.GetFileName(path)}");
        }
        catch (Exception ex)
        {
            Log.Warn($"Title bar: the logo could not be set, keeping the glyph ({ex.Message})");
        }
    }

    /// <summary>Back from the tray: the window is shown again before it is brought forward.</summary>
    public void ShowFromTray()
    {
        try
        {
            AppWindow.Show();
        }
        catch (Exception ex)
        {
            Log.Warn($"Window: could not be shown from the tray ({ex.Message})");
        }

        try
        {
            if (AppWindow.Presenter is OverlappedPresenter presenter &&
                presenter.State == OverlappedPresenterState.Minimized)
            {
                presenter.Restore();
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Window: could not be restored ({ex.Message})");
        }

        Activate();
    }

    private void ResizeAndIcon()
    {
        try
        {
            var settings = SettingsStore.Load();
            var width = Math.Clamp(settings.WindowWidth, 900, 6000);
            var height = Math.Clamp(settings.WindowHeight, 600, 4000);

            // Never wider than the screen this window opens on, so a size saved on a big
            // monitor does not come back half off the edge of a laptop.
            try
            {
                var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary);
                var work = area.WorkArea;
                width = Math.Min(width, Math.Max(900, work.Width - 80));
                height = Math.Min(height, Math.Max(600, work.Height - 80));
            }
            catch (Exception ex)
            {
                Log.Warn($"Window: could not read the screen size ({ex.Message})");
            }

            AppWindow.Resize(new SizeInt32(width, height));

            if (settings.WindowMaximized && AppWindow.Presenter is OverlappedPresenter presenter)
            {
                presenter.Maximize();
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Window: could not resize ({ex.Message})");
        }

        try
        {
            var icon = Path.Combine(AppContext.BaseDirectory, "Assets", "hub.ico");
            if (File.Exists(icon)) AppWindow.SetIcon(icon);
        }
        catch (Exception ex)
        {
            Log.Warn($"Window: could not set the icon ({ex.Message})");
        }
    }

    private string _current = "home";

    /// <summary>How deep the page on screen sits: the rail's pages are one, an app page is two.</summary>
    private int _depth;

    /// <summary>
    /// The intro that plays when an app is opened from the Hub: the app's mark and name over a
    /// dim layer for a moment. It plays on every open, not once: it is the Hub saying which app
    /// is about to appear. The Hub's own switch is what turns it off; Windows' animation setting
    /// only decides whether it moves or is simply shown and taken away.
    /// </summary>
    /// <summary>The capture can hold the intro back, so the move underneath it is the picture.</summary>
    private bool _captureNoIntro;

    /// <summary>Keeps the intro out of the way for the rest of a capture pass.</summary>
    public void CaptureSuppressIntro() => _captureNoIntro = true;

    private void PlayAppIntro(string? id)
    {
        if (_captureNoIntro) return;

        try
        {
            var row = App.Updates.Rows.FirstOrDefault(r => r.Id == id);
            var name = row?.Title ?? id ?? "";
            if (string.IsNullOrWhiteSpace(name))
            {
                Log.Info("Window: the app intro had no app to name, so nothing played");
                return;
            }

            if (row is not null) AppIcons.Fill(IntroMark, row);
            IntroName.Text = name;

            if (!Motion.SettingOn)
            {
                Log.Info($"Window: the app intro is off in Settings, {id} opened without it");
                return;
            }

            if (Motion.WindowsAllows)
            {
                Motion.AppIntro(IntroLayer, IntroMark);
            }
            else
            {
                Log.Info($"Window: Windows has its animation effects off, so the intro for {id} is shown still");
                Motion.AppIntroStill(IntroLayer);
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Window: the app intro could not start ({ex.Message})");
        }
    }

    /// <summary>Whether the intro for the Hub's own window has been played in this process.</summary>
    private bool _startIntroDone;

    /// <summary>
    /// The intro for the Hub itself, once, when its window first appears: the Hub's mark and name
    /// over a dim layer for the same 1.5 seconds the app intro uses. It runs over a page that is
    /// already built and usable underneath, so it never delays Home. Raising the window from the
    /// tray does not play it again, and the capture pass skips it so the pictures stay clean.
    /// </summary>
    private void PlayStartIntro()
    {
        try
        {
            if (_startIntroDone) return;
            _startIntroDone = true;

            if (CaptureMode.FolderFrom(Environment.GetCommandLineArgs()) is not null) return;

            if (!Motion.SettingOn)
            {
                Log.Info("Window: the Hub intro is off in Settings, the window opened without it");
                return;
            }

            var row = App.Updates.Rows.FirstOrDefault(r => r.Id == "matbo-hub");
            if (row is not null) AppIcons.Fill(IntroMark, row);
            IntroName.Text = "MatboHub";

            if (Motion.WindowsAllows)
            {
                Motion.AppIntro(IntroLayer, IntroMark);
            }
            else
            {
                Log.Info("Window: Windows has its animation effects off, so the Hub intro is shown still");
                Motion.AppIntroStill(IntroLayer);
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Window: the Hub intro could not start ({ex.Message})");
        }
    }

    /// <summary>
    /// A line under the title bar when a newer version is installed than the one running. The
    /// updater unpacks the new build beside the old one and hands over, but a handoff that does
    /// not land leaves the window on the previous build, and until now nothing said so.
    /// </summary>
    private void UpdateRestartNote()
    {
        try
        {
            var installed = InstallService.CurrentVersion("matbo-hub");
            var running = InstallService.RunningVersion("matbo-hub");
            var differs = !string.IsNullOrEmpty(installed) && !string.IsNullOrEmpty(running) &&
                          !string.Equals(installed, running, StringComparison.OrdinalIgnoreCase);

            RestartNote.Visibility = differs ? Visibility.Visible : Visibility.Collapsed;
            if (!differs) return;

            RestartNoteText.Text = string.Format(Localization.T("shell.restart"), installed);
            Log.Info($"Window: {installed} is installed and {running} is running, so the restart line is up");
        }
        catch (Exception ex)
        {
            Log.Warn($"Window: the restart line could not be worked out ({ex.Message})");
        }
    }

    private static int DepthOf(Type page) =>
        page == typeof(Pages.AppDetailPage) ? 2 : page == typeof(HomePage) ? 0 : 1;

    private void Nav_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element && element.Tag is string tag)
        {
            // The log says where the person went, so a page that fails to open can be told
            // apart from one that was never asked for.
            Log.Info("Page: " + tag);
            Navigate(tag);
        }
    }

    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _navSettle;

    private void NavSettled(Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object args)
    {
        sender.Stop();
        PerfProbe.End();
    }

    private void Navigate(string tag)
    {
        _current = tag;

        var page = tag switch
        {
            "home" => typeof(HomePage),
            "updates" => typeof(UpdatesPage),
            "whatsnew" => typeof(WhatsNewPage),
            "themes" => typeof(ThemesPage),
            "settings" => typeof(SettingsPage),
            "builder" => BuilderGate.IsUnlocked() ? typeof(BuilderPage) : typeof(AppsPage),
            _ => typeof(AppsPage)
        };

        if (ContentFrame.CurrentSourcePageType != page)
        {
            PerfProbe.Begin("navigation");
            try
            {
                ContentFrame.Navigate(page);
            }
            catch (Exception ex)
            {
                // A page that cannot be built is written down with its own error instead of
                // taking the whole window with it, and the rail goes back to the page that was
                // showing. The page is not hidden: the failure is reported, not swallowed.
                Log.Fatal($"Navigation: {tag} could not be opened", ex);
                throw;
            }

            // Read out once the transition has had time to finish, so the number is the
            // navigation itself and not everything that happens on the page afterwards.
            _navSettle ??= DispatcherQueue.CreateTimer();
            _navSettle.Interval = TimeSpan.FromMilliseconds(800);
            _navSettle.IsRepeating = false;
            _navSettle.Tick -= NavSettled;
            _navSettle.Tick += NavSettled;
            _navSettle.Stop();
            _navSettle.Start();
        }

        ContentFrame.BackStack.Clear();
        UpdateRail();
    }

    /// <summary>What changed, inside the app rather than in a browser.</summary>
    public void ShowWhatsNew() => Navigate("whatsnew");

    /// <summary>Open the Builder page. On a machine that is not his there is nothing to open.</summary>
    public void ShowBuilder()
    {
        if (!BuilderGate.IsUnlocked())
        {
            Navigate("apps");
            return;
        }

        Navigate("builder");
    }

    /// <summary>Open the apps page from anywhere.</summary>
    public void ShowApps() => Navigate("apps");

    /// <summary>
    /// The smallest window the layout is allowed to get, in logical pixels. Below this the
    /// rail, the search box and the page's own controls start to collide, so the window simply
    /// refuses to go smaller instead of drawing a page that cannot be read.
    /// </summary>
    private const int MinLogicalWidth = 860;
    private const int MinLogicalHeight = 600;

    private bool _clamping;

    /// <summary>
    /// Keeps the window at or above the minimum, in the units the screen actually uses: the
    /// limit is logical, so at 150 or 200 percent scaling it is a larger pixel size, which is
    /// the whole point - the layout has to hold at every scaling he runs.
    /// </summary>
    private void ClampToMinimum()
    {
        if (_clamping) return;

        try
        {
            var scale = RootGrid.XamlRoot?.RasterizationScale ?? 1.0;
            var minWidth = (int)Math.Round(MinLogicalWidth * scale);
            var minHeight = (int)Math.Round(MinLogicalHeight * scale);
            var size = AppWindow.Size;
            if (size.Width >= minWidth && size.Height >= minHeight) return;

            _clamping = true;
            AppWindow.Resize(new Windows.Graphics.SizeInt32(
                Math.Max(size.Width, minWidth), Math.Max(size.Height, minHeight)));
        }
        catch (Exception ex)
        {
            Log.Warn($"Window: could not hold the minimum size ({ex.Message})");
        }
        finally
        {
            _clamping = false;
        }
    }

    /// <summary>How many pixels one layout point is on this screen. Only the capture uses it.</summary>
    public double UiScale => RootGrid.XamlRoot?.RasterizationScale ?? 1.0;

    /// <summary>The tree the capture mode renders. Only that mode uses it.</summary>
    public FrameworkElement CaptureRoot => RootGrid;

    /// <summary>Sizes the window for a capture, wide or narrow, and never maximised.</summary>
    private void HookMinimumSize()
    {
        try
        {
            AppWindow.Changed += (_, args) =>
            {
                if (args.DidSizeChange) ClampToMinimum();
            };
        }
        catch (Exception ex)
        {
            Log.Warn($"Window: could not watch the size ({ex.Message})");
        }
    }

    public void CaptureSize(int width, int height)
    {
        try
        {
            if (AppWindow.Presenter is OverlappedPresenter presenter) presenter.Restore();

            // The window itself cannot be wider than the screen it is on, so the tree is laid out
            // at the size asked for and the window is a viewport onto it. A build machine's desktop
            // is 1024 wide; the wide layout still has to be seen.
            RootGrid.Width = width;
            RootGrid.Height = height;
            try { AppWindow.Resize(new SizeInt32(width, height)); } catch { }
            RootGrid.UpdateLayout();
        }
        catch (Exception ex)
        {
            Log.Warn($"Capture: the window could not be sized ({ex.Message})");
        }
    }

    private FrameworkElement? _faceStrip;

    /// <summary>
    /// Three cards side by side, one for each face of the action - download, update, open -
    /// laid over the shell so the three can be looked at in one picture instead of described.
    /// </summary>
    public void CaptureFaces()
    {
        try
        {
            var strip = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 16,
                Padding = new Thickness(28),
                Background = new SolidColorBrush(Palette.Bg),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            var faces = new (string id, string title, string desc, string installed, string available, bool update)[]
            {
                ("faces-download", "Transfer", "Copy, verify, resume", "", "1.1.0", false),
                ("faces-update", "Project Archiver", "Archive and restore", "0.2.5", "0.2.6", true),
                ("faces-open", "Video Assets", "Scenes, notes, media", "0.2.6", "0.2.6", false)
            };

            foreach (var f in faces)
            {
                var row = new Models.AppRow
                {
                    Id = f.id,
                    Title = f.title,
                    Description = f.desc,
                    InstalledVersion = f.installed,
                    AvailableVersion = f.available,
                    HasUpdate = f.update,
                    CanInstall = !string.IsNullOrEmpty(f.available)
                };

                strip.Children.Add(Pages.AppCard.Build(row, _ => { }));
            }

            Grid.SetRowSpan(strip, 2);
            _faceStrip = strip;
            RootGrid.Children.Add(strip);
        }
        catch (Exception ex)
        {
            Log.Warn($"Capture: the three faces could not be laid out ({ex.Message})");
        }
    }

    private FrameworkElement? _groundStrip;

    /// <summary>
    /// Two cards, the same in everything but the ground: the left one flat, the right one with
    /// the faint lift the card wears now. Laid side by side so the two can be judged in one
    /// picture, since a ground is easier to choose between when both are in front of you.
    /// </summary>
    public void CaptureGrounds()
    {
        try
        {
            var strip = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 16,
                Padding = new Thickness(28),
                Background = new SolidColorBrush(Palette.Bg),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            var row = new Models.AppRow
            {
                Id = "transfer",
                Title = "Transfer",
                Description = "Copy, verify, resume",
                AvailableVersion = "1.1.0",
                CanInstall = true
            };

            var flat = new SolidColorBrush(Palette.Surface);
            strip.Children.Add(Pages.AppCard.Build(row, _ => { }, groundBrush: flat));
            strip.Children.Add(Pages.AppCard.Build(row, _ => { }));

            Grid.SetRowSpan(strip, 2);
            _groundStrip = strip;
            RootGrid.Children.Add(strip);
        }
        catch (Exception ex)
        {
            Log.Warn($"Capture: the two grounds could not be laid out ({ex.Message})");
        }
    }

    private FrameworkElement? _artStrip;

    /// <summary>
    /// One card twice, the same in everything but the art: the icon softened and dimmed on the
    /// left, the icon sharp over a stronger band on the right. The two answers to the question of
    /// what fills a card's field, in one picture.
    /// </summary>
    public void CaptureArt()
    {
        try
        {
            var strip = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 16,
                Padding = new Thickness(28),
                Background = new SolidColorBrush(Palette.Bg),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            // One app, three compositions, so the choice is made by pointing rather than by
            // describing: rings, dots and bands, all in the same app's colour.
            var row = App.Updates.Rows.FirstOrDefault(r => r.Id == "transfer") ?? new Models.AppRow
            {
                Id = "transfer",
                Title = "Transfer",
                Description = "Copy, verify, resume",
                IconUrl = "https://raw.githubusercontent.com/magdy111/MatboHub/main/assets/icons/transfer-256.png",
                AvailableVersion = "1.1.0",
                CanInstall = true
            };

            foreach (var style in new[]
                     {
                         Services.PosterStyle.Rings, Services.PosterStyle.Dots, Services.PosterStyle.Bands
                     })
            {
                strip.Children.Add(Pages.AppCard.Build(row, _ => { }, artStyle: Pages.AppCard.CardArt.Poster, poster: style));
            }

            Grid.SetRowSpan(strip, 2);
            _artStrip = strip;
            RootGrid.Children.Add(strip);
        }
        catch (Exception ex)
        {
            Log.Warn($"Capture: the two art treatments could not be laid out ({ex.Message})");
        }
    }

    /// <summary>The Today shape on all four apps at once, at the size they are really drawn.</summary>
    public void CaptureToday()
    {
        try
        {
            var strip = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 16,
                Padding = new Thickness(28),
                Background = new SolidColorBrush(Palette.Bg),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            var wanted = new[] { "transfer", "project-archiver", "video-assets", "matbo-hub", "appshub" };
            var rows = new System.Collections.Generic.List<Models.AppRow>();
            foreach (var id in wanted)
            {
                var found = App.Updates.Rows.FirstOrDefault(r => r.Id == id);
                if (found is not null && rows.All(r => r.Title != found.Title))
                {
                    rows.Add(found);
                }
            }

            if (rows.Count == 0)
            {
                rows.Add(new Models.AppRow
                {
                    Id = "transfer",
                    Title = "Transfer",
                    Description = "Copy, verify, resume",
                    IconUrl = "https://raw.githubusercontent.com/magdy111/MatboHub/main/assets/icons/transfer-256.png",
                    AvailableVersion = "1.1.0",
                    CanInstall = true
                });
            }

            foreach (var row in rows)
            {
                strip.Children.Add(Pages.AppCard.Build(row, _ => { }, artStyle: Pages.AppCard.CardArt.Today));
            }

            Grid.SetRowSpan(strip, 2);
            _artStrip = strip;
            RootGrid.Children.Add(strip);
        }
        catch (Exception ex)
        {
            Log.Warn($"Capture: the Today cards could not be laid out ({ex.Message})");
        }
    }

    /// <summary>Both card types in one picture: the wide Today card, and a row with its header.</summary>
    public void CaptureBoth()
    {
        try
        {
            var column = new StackPanel
            {
                Orientation = Orientation.Vertical,
                Spacing = 20,
                Padding = new Thickness(28),
                Background = new SolidColorBrush(Palette.Bg),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            Models.AppRow Row(string id, string title, string description, string icon)
            {
                var found = App.Updates.Rows.FirstOrDefault(r => r.Id == id);
                if (found is not null) return found;
                return new Models.AppRow
                {
                    Id = id,
                    Title = title,
                    Description = description,
                    IconUrl = $"https://raw.githubusercontent.com/magdy111/MatboHub/main/assets/icons/{icon}-256.png",
                    AvailableVersion = "1.0.5",
                    CanInstall = true
                };
            }

            var transfer = Row("transfer", "Transfer", "Copy, verify, resume", "transfer");
            var archiver = Row("project-archiver", "Project Archiver", "Archive and restore", "project-archiver");
            var video = Row("video-assets", "Video Assets", "Scenes, notes, media", "video-assets");

            // The wide card: the words are on the art.
            column.Children.Add(Pages.AppCard.Build(transfer, _ => { }, wide: true, artStyle: Pages.AppCard.CardArt.Today));

            // The row: a section header on the page, then cards that are picture plus strip.
            var header = new StackPanel { Spacing = 2, Margin = new Thickness(2, 6, 0, 0) };
            header.Children.Add(new TextBlock
            {
                Text = "NOW AVAILABLE",
                FontSize = 10,
                CharacterSpacing = 140,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Palette.QuietSoft)
            });
            header.Children.Add(new TextBlock
            {
                Text = "Your apps, one window",
                FontSize = 21,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Palette.TextSoft)
            });
            header.Children.Add(new TextBlock
            {
                Text = "Copy and resume, archive and restore, scenes and media.",
                FontSize = 12.5,
                Foreground = new SolidColorBrush(Palette.QuietSoft)
            });
            column.Children.Add(header);

            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
            foreach (var r in new[] { transfer, archiver, video })
            {
                row.Children.Add(Pages.AppCard.Build(r, _ => { }, artStyle: Pages.AppCard.CardArt.Art));
            }

            column.Children.Add(row);

            Grid.SetRowSpan(column, 2);
            _artStrip = column;
            RootGrid.Children.Add(column);
        }
        catch (Exception ex)
        {
            Log.Warn($"Capture: the two card types could not be laid out ({ex.Message})");
        }
    }

    /// <summary>Takes the two art treatments away again, so the next page draws on its own.</summary>
    public void CaptureClearArt()
    {
        try
        {
            if (_artStrip is not null) RootGrid.Children.Remove(_artStrip);
            _artStrip = null;
        }
        catch (Exception ex)
        {
            Log.Warn($"Capture: the art overlay could not be removed ({ex.Message})");
        }
    }

    /// <summary>Takes the two grounds away again, so the next page draws on its own.</summary>
    public void CaptureClearGrounds()
    {
        try
        {
            if (_groundStrip is not null) RootGrid.Children.Remove(_groundStrip);
            _groundStrip = null;
        }
        catch (Exception ex)
        {
            Log.Warn($"Capture: the grounds overlay could not be removed ({ex.Message})");
        }
    }

    /// <summary>Takes the three faces away again, so the next page draws on its own.</summary>
    public void CaptureClearFaces()
    {
        try
        {
            if (_faceStrip is not null) RootGrid.Children.Remove(_faceStrip);
            _faceStrip = null;
        }
        catch (Exception ex)
        {
            Log.Warn($"Capture: the faces overlay could not be removed ({ex.Message})");
        }
    }

    /// <summary>Opens one of the rail's pages for a capture.</summary>
    public void CaptureNavigate(string tag) => Navigate(tag);

    /// <summary>
    /// Opens one app's page from its own card, so the card hands itself over and the page takes
    /// it: the capture photographs the real morph rather than a page that was simply put up.
    /// </summary>
    public void CaptureOpenAppFromCard(string id)
    {
        if (ContentFrame.Content is DependencyObject root && CardFor(root, id) is { } card)
        {
            Services.Motion.MorphToPage(card);
        }

        CaptureOpenApp(id);
    }

    private static FrameworkElement? CardFor(DependencyObject node, string id)
    {
        if (node is FrameworkElement element && element.Tag is string tag && tag == id) return element;

        var children = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(node);
        for (var i = 0; i < children; i++)
        {
            if (CardFor(Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(node, i), id) is { } found) return found;
        }

        return null;
    }

    /// <summary>Opens one app's page, the way the lists do.</summary>
    public void CaptureOpenApp(string id)
    {
        _current = "apps";
        ContentFrame.Navigate(typeof(Pages.AppDetailPage), id);
        ContentFrame.BackStack.Clear();
        UpdateRail();
    }

    /// <summary>Presses the Updates page's own cancel, for a capture of a transfer running.</summary>
    public bool CapturePressCancel()
    {
        if (ContentFrame.Content is not Pages.UpdatesPage page) return false;
        page.CapturePressCancel();
        return true;
    }

    /// <summary>
    /// Put a page in force while the window is open: paint the shell with it and rebuild the page
    /// that is showing, because a page reads the palette once while it builds.
    /// </summary>
    /// <summary>
    /// The frame and the title bar follow a palette picked in the shared UI. The XAML pages are
    /// hidden while the web view is up, so this paints what is still native without rebuilding
    /// the page tree behind the web view.
    /// </summary>
    public void ApplyThemeChrome(ThemeSpec spec)
    {
        Palette.Use(spec);
        RootGrid.RequestedTheme = spec.Light ? ElementTheme.Light : ElementTheme.Dark;
        RootGrid.Background = new SolidColorBrush(Palette.Bg);
        TryExtendTitleBar();
        ThemeStore.Publish(spec);
    }

    public void ApplyTheme(ThemeSpec spec)
    {
        Palette.Use(spec);
        RootGrid.RequestedTheme = spec.Light ? ElementTheme.Light : ElementTheme.Dark;
        RootGrid.Background = new SolidColorBrush(Palette.Bg);
        TryExtendTitleBar();
        ThemeStore.Publish(spec);
        var current = string.IsNullOrEmpty(_current) ? "home" : _current;
        ContentFrame.Content = null;
        Navigate(current);
        UpdateRail();
    }

    private void UpdateRail()
    {
        Paint(HomeNav, HomeIcon, HomeLabel, _current == "home");
        Paint(AppsNav, AppsIcon, AppsLabel, _current == "apps");
        Paint(UpdatesNav, UpdatesIcon, UpdatesLabel, _current == "updates");
        Paint(ThemesNav, ThemesIcon, ThemesLabel, _current == "themes");
        Paint(BuilderNav, BuilderIcon, BuilderLabel, _current == "builder");
        Paint(WhatsNewNav, WhatsNewIcon, WhatsNewLabel, _current == "whatsnew");
        Paint(SettingsNav, SettingsIcon, SettingsLabel, _current == "settings");
    }

    private static void Paint(Button button, FontIcon icon, TextBlock label, bool active)
    {
        var brush = new SolidColorBrush(active ? Palette.Text : Palette.TextMuted);

        icon.Foreground = brush;
        label.Foreground = brush;
        label.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
        button.Background = active
            ? new SolidColorBrush(Palette.Surface)
            : new SolidColorBrush(Microsoft.UI.Colors.Transparent);
    }

    private static Brush Resource(string key, string fallbackKey)
    {
        if (Application.Current.Resources.TryGetValue(key, out var value) && value is Brush brush) return brush;
        if (Application.Current.Resources.TryGetValue(fallbackKey, out var other) && other is Brush fallback) return fallback;
        return new SolidColorBrush(Microsoft.UI.Colors.Gray);
    }

    private void Lang_Click(object sender, RoutedEventArgs e) => Localization.Toggle();

    /// <summary>
    /// The language changes in place: the shell mirrors, every page is rebuilt with the
    /// other words, and the window never closes. Nothing here needs a restart.
    /// </summary>
    private void OnLanguageChanged()
    {
        Log.Info("Language: switched to " + (Localization.IsArabic ? "Arabic" : "English"));
        ApplyLanguage();

        if (ContentFrame.CurrentSourcePageType == typeof(AppDetailPage) && !string.IsNullOrEmpty(App.LastDetailId))
        {
            ContentFrame.Navigate(typeof(AppDetailPage), App.LastDetailId);
            return;
        }

        var current = ContentFrame.CurrentSourcePageType;
        if (current is not null)
        {
            ContentFrame.Navigate(current);
        }
    }

    private void ApplyLanguage()
    {
        try
        {
            RootGrid.FlowDirection = Localization.Direction;

            // The caption buttons stay on the right in Arabic, so the title steps aside
            // rather than the buttons moving.
            AppTitleBar.Padding = Localization.IsArabic
                ? new Thickness(0, 0, Tokens.ShellCaptionButtons, 0)
                : Tokens.TitleBarPadding;

            Localization.Apply(RootGrid);
            LangLabel.Text = Localization.T("lang.switch");

            // The visible word on the switch is the language it goes to, so its name says what it
            // is instead; the search box is named after what it searches.
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(LangButton, Localization.T("lang.name"));
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(SearchBox, Localization.T("shell.search"));
            UpdateCheckState();
        }
        catch (Exception ex)
        {
            Log.Warn($"Language: the shell could not be updated ({ex.Message})");
        }
    }

    private void UpdateCheckState()
    {
        try
        {
            CheckStateText.Text = App.Updates.IsOffline
                ? Localization.T("updates.offline")
                : App.Updates.LastGoodCheck is { } when
                    ? string.Format(Localization.T("shell.checked"), when.ToString("HH:mm"))
                    : Localization.T("shell.never");
        }
        catch
        {
            CheckStateText.Text = "";
        }
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        ShellState.Query = SearchBox.Text ?? "";

        if (_current != "apps" && !string.IsNullOrEmpty(ShellState.Query))
        {
            Navigate("apps");
        }

        ShellState.RaiseChanged();
    }
}

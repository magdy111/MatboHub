using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using VideoAssets.Models;
using VideoAssets.Pages;
using VideoAssets.Services;
using Windows.Graphics;
using Windows.Media.Core;
using Windows.Storage;

namespace VideoAssets;

public sealed partial class MainWindow : Window
{
    private bool _started;
    private string _current = "scenes";

    public MainWindow()
    {
        InitializeComponent();
        Log.Info("MainWindow: XAML loaded");

        Workspace.Attach(DispatcherQueue);
        TrySetBackdrop();
        TryExtendTitleBar();
        Resize();

        Workspace.Changed += (_, _) => DispatcherQueue.TryEnqueue(() =>
        {
            RefreshTabs();
            RefreshStatus();
        });
        Workspace.StatusChanged += (_, _) => DispatcherQueue.TryEnqueue(() => RefreshStatus());

        Activated += OnFirstActivated;
        Closed += (_, _) =>
        {
            SaveSize();
            App.Shutdown();
        };

        Loc.Changed += (_, _) => DispatcherQueue.TryEnqueue(() => ApplyLanguage());

        // The keys come from wherever the focus is: the card he pressed keeps it while the
        // viewer is over the page, so the window listens above both of them.
        RootGrid.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(KeysWhileOpen), true);
        ApplyLanguage(rebuildPage: false);
        Log.Info("MainWindow: ready");
    }

    /// <summary>
    /// Switches the whole window to the chosen language, live: the words, the reading direction
    /// (the rail moves to the other side with it) and the page on screen.
    /// </summary>
    private void ApplyLanguage(bool rebuildPage = true)
    {
        try
        {
            RootGrid.FlowDirection = Loc.Direction;
            Loc.Apply(RootGrid);

            SearchBox.PlaceholderText = Loc.T("Search this project");
            LangButton.Content = Loc.IsArabic ? "English" : "العربية";
            ScenesLabel.Text = Loc.T("Scenes");
            NotesLabel.Text = Loc.T("Notes");
            FavouritesLabel.Text = Loc.T("Favourites");
            UsedLabel.Text = Loc.T("Used");
            SettingsLabel.Text = Loc.T("Settings");
            ScenesNav.SetValue(Microsoft.UI.Xaml.Automation.AutomationProperties.NameProperty, Loc.T("Scenes"));
            NotesNav.SetValue(Microsoft.UI.Xaml.Automation.AutomationProperties.NameProperty, Loc.T("Notes"));
            FavouritesNav.SetValue(Microsoft.UI.Xaml.Automation.AutomationProperties.NameProperty, Loc.T("Favourites"));
            UsedNav.SetValue(Microsoft.UI.Xaml.Automation.AutomationProperties.NameProperty, Loc.T("Used"));
            SettingsNav.SetValue(Microsoft.UI.Xaml.Automation.AutomationProperties.NameProperty, Loc.T("Settings"));
            LangButton.SetValue(Microsoft.UI.Xaml.Automation.AutomationProperties.NameProperty, Loc.T("Language"));

            ViewerPrev.Content = Arrow(Loc.IsArabic ? "\uE76C" : "\uE76B");
            ViewerNext.Content = Arrow(Loc.IsArabic ? "\uE76B" : "\uE76C");
            ViewerOpenFolder.Content = Loc.T("Open in its folder");
            ViewerClose.SetValue(Microsoft.UI.Xaml.Automation.AutomationProperties.NameProperty, Loc.T("Close"));
            ViewerPrev.SetValue(Microsoft.UI.Xaml.Automation.AutomationProperties.NameProperty, Loc.T("Previous"));
            ViewerNext.SetValue(Microsoft.UI.Xaml.Automation.AutomationProperties.NameProperty, Loc.T("Next"));
            ViewerOpenFolder.SetValue(Microsoft.UI.Xaml.Automation.AutomationProperties.NameProperty, Loc.T("Open in its folder"));
            RepaintViewer();

            RefreshTabs();
            RefreshStatus();

            if (rebuildPage && ContentFrame.Content is FrameworkElement shown)
            {
                // The page on screen keeps its scene, its list and its scroll: its static words are
                // switched here and its own words are drawn again by Refresh.
                Loc.Apply(shown);
                (shown as IPageRefresh)?.Refresh();
            }

            Log.Info("MainWindow: language applied (" + (Loc.IsArabic ? "ar" : "en") + ")");
        }
        catch (Exception ex)
        {
            Log.Error("MainWindow: the language could not be applied", ex);
        }
    }

    private void Lang_Click(object sender, RoutedEventArgs e)
    {
        Log.Info("MainWindow: language button pressed");
        Loc.Toggle();
    }

    private void OnFirstActivated(object sender, WindowActivatedEventArgs args)
    {
        if (_started) return;
        _started = true;

        try
        {
            Navigate("scenes");
        }
        catch (Exception ex)
        {
            Log.Fatal("The first page could not be shown", ex);
        }
    }

    private void TrySetBackdrop()
    {
        try
        {
            if (MicaController.IsSupported())
            {
                SystemBackdrop = new MicaBackdrop { Kind = MicaKind.BaseAlt };
                Log.Info("Backdrop: Mica");
                return;
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Backdrop: Mica failed ({ex.Message})");
        }

        try
        {
            if (Application.Current.Resources.TryGetValue("ApplicationPageBackgroundThemeBrush", out var value)
                && value is Brush brush)
            {
                RootGrid.Background = brush;
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Backdrop: solid background failed ({ex.Message})");
        }
    }

    private void TryExtendTitleBar()
    {
        try
        {
            ExtendsContentIntoTitleBar = true;
            SetTitleBar(AppTitleBar);
        }
        catch (Exception ex)
        {
            Log.Warn($"Title bar: could not extend ({ex.Message})");
        }
    }

    private void Resize()
    {
        try
        {
            var width = Workspace.Settings.WindowWidth > 700 ? Workspace.Settings.WindowWidth : 1280;
            var height = Workspace.Settings.WindowHeight > 500 ? Workspace.Settings.WindowHeight : 800;
            AppWindow.Resize(new SizeInt32(width, height));
        }
        catch (Exception ex)
        {
            Log.Warn($"Window: could not size itself ({ex.Message})");
        }
    }

    private void SaveSize()
    {
        try
        {
            if (AppWindow.Presenter is OverlappedPresenter presenter
                && presenter.State == OverlappedPresenterState.Maximized)
            {
                return;
            }

            var size = AppWindow.Size;
            if (size.Width < 700 || size.Height < 500) return;

            Workspace.Settings.WindowWidth = size.Width;
            Workspace.Settings.WindowHeight = size.Height;
            Workspace.Save();
        }
        catch (Exception ex)
        {
            Log.Warn($"Window: the size could not be saved ({ex.Message})");
        }
    }

    // ---- the project tabs -------------------------------------------------------------

    private void RefreshTabs()
    {
        try
        {
            TabsHost.Children.Clear();

            foreach (var project in Workspace.Settings.Projects)
            {
                var open = project.Id == Workspace.CurrentId;
                var tab = new Button
                {
                    Content = project.Name,
                    Tag = project.Id,
                    Height = 28,
                    Padding = new Thickness(12, 0, 12, 0),
                    FontSize = 11.5,
                    CornerRadius = new CornerRadius(6),
                    Background = open
                        ? (Brush)Application.Current.Resources["CardBackgroundFillColorDefaultBrush"]
                        : new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                    BorderThickness = open ? new Thickness(1) : new Thickness(0)
                };

                if (open) tab.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
                tab.Click += (_, _) =>
                {
                    Log.Info($"MainWindow: tab {project.Name}");
                    Workspace.SwitchTo(project.Id);
                };
                Motion.Lift(tab, 1.01, 1);
                TabsHost.Children.Add(tab);
            }

            var add = new Button
            {
                Content = Loc.T("+  Add folder"),
                Height = 28,
                Padding = new Thickness(12, 0, 12, 0),
                FontSize = 11.5,
                CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                BorderThickness = new Thickness(1),
                BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"]
            };
            add.Click += AddFolder_Click;
            Motion.Lift(add, 1.01, 1);
            TabsHost.Children.Add(add);
        }
        catch (Exception ex)
        {
            Log.Error("MainWindow: the tabs could not be drawn", ex);
        }
    }

    private async void AddFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Log.Info("MainWindow: add folder pressed");
            var folder = await Pickers.FolderAsync(this);
            if (string.IsNullOrEmpty(folder)) { Log.Info("MainWindow: no folder chosen"); return; }

            Log.Info("MainWindow: folder chosen");
            await Workspace.AddFolderAsync(folder);
            Navigate("scenes");
        }
        catch (Exception ex)
        {
            Log.Error("MainWindow: the folder could not be added", ex);
        }
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        Workspace.SetSearch(SearchBox.Text);
    }

    private void RefreshStatus()
    {
        try
        {
            StatusText.Text = Workspace.Status;
        }
        catch (Exception)
        {
            // a status line is not worth an error
        }
    }

    // ---- the rail ---------------------------------------------------------------------

    private void Nav_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element && element.Tag is string tag)
        {
            Navigate(tag);
        }
    }

    /// <summary>A second launch asked for this window: shown, restored if minimized, in front.</summary>
    public void BringForward()
    {
        try
        {
            Log.Info("Window: bringing the window forward");
            AppWindow.Show();

            if (AppWindow.Presenter is OverlappedPresenter presenter &&
                presenter.State == OverlappedPresenterState.Minimized)
            {
                presenter.Restore();
            }

            Activate();
        }
        catch (Exception ex)
        {
            Log.Warn($"Window: could not be brought forward ({ex.Message})");
        }
    }

    public void ShowSettings() => Navigate("settings");

    /// <summary>Open a scene from another page.</summary>
    public void ShowScene(string scene)
    {
        Workspace.PendingScene = scene;
        Navigate("scenes");
        if (ContentFrame.Content is IPageRefresh page) page.Refresh();
    }

    // ---- one card, big ------------------------------------------------------------------

    private IReadOnlyList<MediaItem> _viewerItems = Array.Empty<MediaItem>();
    private int _viewerIndex = -1;
    private MediaPlayerElement? _viewerPlayer;

    /// <summary>
    /// The card he pressed, big, over the page: the picture at its own size with zoom, or the
    /// clip playing with its transport. The list is the one on screen, so the arrows walk it in
    /// the order he sees it.
    /// </summary>
    public void ShowViewer(IReadOnlyList<MediaItem> items, int index)
    {
        try
        {
            if (items is null || items.Count == 0) return;
            if (index < 0 || index >= items.Count) index = 0;

            _viewerItems = items.ToList();
            _viewerIndex = index;

            FillViewer();

            Viewer.Visibility = Visibility.Visible;
            Motion.Reveal(Viewer, 0);

            Log.Info($"Viewer: opened {_viewerItems[_viewerIndex].Name} ({_viewerIndex + 1} of {_viewerItems.Count})");
        }
        catch (Exception ex)
        {
            Log.Error("Viewer: it could not be opened", ex);
        }
    }

    public void CloseViewer()
    {
        try
        {
            if (Viewer.Visibility == Visibility.Collapsed) return;

            StopClip();
            ViewerHost.Children.Clear();
            Viewer.Visibility = Visibility.Collapsed;
            _viewerItems = Array.Empty<MediaItem>();
            _viewerIndex = -1;
            Log.Info("Viewer: closed");
        }
        catch (Exception ex)
        {
            Log.Warn($"Viewer: it could not be closed ({ex.Message})");
        }
    }

    private void FillViewer()
    {
        try
        {
            StopClip();
            ViewerHost.Children.Clear();

            var item = _viewerItems[_viewerIndex];
            RepaintViewer();

            var many = _viewerItems.Count > 1;
            ViewerPrev.Visibility = many ? Visibility.Visible : Visibility.Collapsed;
            ViewerNext.Visibility = many ? Visibility.Visible : Visibility.Collapsed;

            if (item.IsVideo) ShowClip(item);
            else ShowStill(item);

            // The button words come from the table; the name and the meta line are his own data.
            ViewerOpenFolder.Content = Loc.T("Open in its folder");
        }
        catch (Exception ex)
        {
            Log.Error("Viewer: the card could not be shown", ex);
        }
    }

    /// <summary>The name, the kind and the size, and how to get around once it is open.</summary>
    private void RepaintViewer()
    {
        if (_viewerIndex < 0 || _viewerIndex >= _viewerItems.Count) return;

        var item = _viewerItems[_viewerIndex];
        ViewerName.Text = item.Name;
        ViewerMeta.Text = Describe(item);
        ViewerHint.Text = item.IsVideo
            ? Loc.T("It plays here. Left and right move through the scene, Esc closes.")
            : Loc.T("Ctrl + scroll or pinch to zoom, double-click to zoom in, Esc closes.");
    }

    private static string Describe(MediaItem item)
    {
        var parts = new List<string> { Loc.T(item.IsVideo ? "Clip" : "Still") };
        if (item.IsVideo && !string.IsNullOrEmpty(item.DurationText)) parts.Add(Number(item.DurationText));
        if (item.Bytes > 0) parts.Add(Number(Mega(item.Bytes)));
        return string.Join(" \u00b7 ", parts);
    }

    /// <summary>
    /// A number and its unit are one piece, so a right-to-left line reads "12.4 MB" and not
    /// "MB 12.4". The isolates are invisible; they only hold the piece together.
    /// </summary>
    private static string Number(string text) => "\u2066" + text + "\u2069";

    private static FontIcon Arrow(string glyph) => new() { Glyph = glyph, FontSize = 12 };

    private static string Mega(long bytes)
    {
        var megabytes = bytes / 1048576.0;
        if (megabytes >= 1) return megabytes.ToString("0.0", CultureInfo.InvariantCulture) + " MB";
        return Math.Max(1, bytes / 1024) + " KB";
    }

    /// <summary>A still opens at the size of the window, and can be zoomed into without a crop.</summary>
    private void ShowStill(MediaItem item)
    {
        var picture = new Image
        {
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        var frame = new ScrollViewer
        {
            Content = picture,
            ZoomMode = ZoomMode.Enabled,
            MinZoomFactor = 1,
            MaxZoomFactor = 8,
            HorizontalScrollMode = ScrollMode.Enabled,
            VerticalScrollMode = ScrollMode.Enabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch
        };

        var bitmap = new BitmapImage();

        bitmap.ImageOpened += (_, _) =>
        {
            try
            {
                ViewerMeta.Text = Describe(item) + " \u00b7 "
                    + Number(bitmap.PixelWidth + " \u00d7 " + bitmap.PixelHeight);
            }
            catch (Exception ex)
            {
                Log.Warn($"Viewer: the picture size could not be read ({ex.Message})");
            }
        };

        bitmap.ImageFailed += (_, args) =>
        {
            Log.Warn($"Viewer: {item.Name} could not be read as a picture ({args.ErrorMessage})");
            ViewerMeta.Text = Loc.T("This file could not be opened.");
        };

        try
        {
            bitmap.UriSource = new Uri(Path.GetFullPath(item.Path));
        }
        catch (Exception ex)
        {
            Log.Warn($"Viewer: {item.Name} has no path to read ({ex.Message})");
            ViewerMeta.Text = Loc.T("This file could not be opened.");
        }

        picture.Source = bitmap;

        picture.DoubleTapped += (_, e) =>
        {
            try
            {
                var point = e.GetPosition(frame);
                var before = frame.ZoomFactor;
                var target = before > 1.01f ? 1f : 2.5f;
                var scale = target / before;

                frame.ChangeView(
                    (frame.HorizontalOffset + point.X) * scale - point.X,
                    (frame.VerticalOffset + point.Y) * scale - point.Y,
                    target,
                    false);

                e.Handled = true;
            }
            catch (Exception ex)
            {
                Log.Warn($"Viewer: the zoom did not happen ({ex.Message})");
            }
        };

        ViewerHost.Children.Add(frame);
        Log.Info($"Viewer: still {item.Name}");
    }

    /// <summary>A clip opens playing, with the transport under it, and stops when the card is closed.</summary>
    private async void ShowClip(MediaItem item)
    {
        var player = new MediaPlayerElement
        {
            AreTransportControlsEnabled = true,
            Stretch = Stretch.Uniform,
            AutoPlay = true,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch
        };

        _viewerPlayer = player;

        player.Loaded += (_, _) =>
        {
            try
            {
                if (player.MediaPlayer is not { } media) return;
                media.MediaFailed += (_, args) => Log.Warn($"Viewer: {item.Name} did not play ({args.ErrorMessage})");
            }
            catch (Exception ex)
            {
                Log.Warn($"Viewer: {item.Name} could not be played ({ex.Message})");
            }
        };

        ViewerHost.Children.Add(player);

        try
        {
            var file = await StorageFile.GetFileFromPathAsync(item.Path);

            // Closed or moved on to another card while the file was opening: leave it alone.
            if (!ReferenceEquals(_viewerPlayer, player)) return;

            player.Source = MediaSource.CreateFromStorageFile(file);

            try
            {
                player.MediaPlayer?.Play();
            }
            catch (Exception ex)
            {
                Log.Warn($"Viewer: {item.Name} did not start playing ({ex.Message})");
            }

            Log.Info($"Viewer: clip {item.Name}");
        }
        catch (Exception ex)
        {
            Log.Warn($"Viewer: {item.Name} could not be opened for playback ({ex.Message})");
            ViewerMeta.Text = Loc.T("This file could not be opened.");
        }
    }

    private void StopClip()
    {
        var player = _viewerPlayer;
        _viewerPlayer = null;
        if (player is null) return;

        try
        {
            if (player.MediaPlayer is { } media)
            {
                media.Pause();
                media.Source = null;
            }

            player.Source = null;
            Log.Info("Viewer: the clip was stopped");
        }
        catch (Exception ex)
        {
            Log.Warn($"Viewer: the clip could not be stopped ({ex.Message})");
        }
    }

    private void StepViewer(int delta)
    {
        if (_viewerItems.Count < 2) return;

        _viewerIndex = ((_viewerIndex + delta) % _viewerItems.Count + _viewerItems.Count) % _viewerItems.Count;
        FillViewer();
        Motion.Reveal(ViewerHost, 0);

        Log.Info($"Viewer: {_viewerItems[_viewerIndex].Name} ({_viewerIndex + 1} of {_viewerItems.Count})");
    }

    private void ViewerShade_Tapped(object sender, TappedRoutedEventArgs e)
    {
        Log.Info("Viewer: the shade was pressed");
        CloseViewer();
    }

    private void ViewerClose_Click(object sender, RoutedEventArgs e) => CloseViewer();

    private void ViewerPrev_Click(object sender, RoutedEventArgs e) => StepViewer(Loc.IsArabic ? 1 : -1);

    private void ViewerNext_Click(object sender, RoutedEventArgs e) => StepViewer(Loc.IsArabic ? -1 : 1);

    /// <summary>Esc closes it, the two arrows walk the scene. Nothing here fires when it is closed.</summary>
    private void KeysWhileOpen(object sender, KeyRoutedEventArgs e)
    {
        if (Viewer.Visibility != Visibility.Visible) return;

        switch (e.Key)
        {
            case Windows.System.VirtualKey.Escape:
                CloseViewer();
                e.Handled = true;
                break;
            case Windows.System.VirtualKey.Left:
                StepViewer(Loc.IsArabic ? 1 : -1);
                e.Handled = true;
                break;
            case Windows.System.VirtualKey.Right:
                StepViewer(Loc.IsArabic ? -1 : 1);
                e.Handled = true;
                break;
        }
    }

    private void ViewerOpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (_viewerIndex < 0 || _viewerIndex >= _viewerItems.Count) return;

        var item = _viewerItems[_viewerIndex];

        try
        {
            var folder = Path.GetDirectoryName(item.Path);
            if (string.IsNullOrEmpty(folder)) return;

            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = "/select,\"" + item.Path + "\"",
                UseShellExecute = true
            });

            Log.Info($"Viewer: folder opened for {item.Name}");
        }
        catch (Exception ex)
        {
            Log.Warn($"Viewer: the folder could not be opened ({ex.Message})");
        }
    }

    private void Navigate(string tag)
    {
        Log.Info($"MainWindow: page {tag}");
        _current = tag;

        var page = tag switch
        {
            "notes" => typeof(NotesPage),
            "favourites" => typeof(MarksPage),
            "used" => typeof(MarksPage),
            "settings" => typeof(SettingsPage),
            _ => typeof(ScenesPage)
        };

        if (tag is "favourites" or "used")
        {
            App.MarkMode = tag == "used" ? MarksMode.Used : MarksMode.Favourites;
        }

        if (ContentFrame.CurrentSourcePageType != page)
        {
            ContentFrame.Navigate(page);
        }
        else
        {
            (ContentFrame.Content as Page)?.DispatcherQueue.TryEnqueue(() => (ContentFrame.Content as IPageRefresh)?.Refresh());
        }

        ContentFrame.BackStack.Clear();
        UpdateRail();
    }

    private void UpdateRail()
    {
        Paint(ScenesNav, ScenesIcon, ScenesLabel, _current == "scenes");
        Paint(NotesNav, NotesIcon, NotesLabel, _current == "notes");
        Paint(FavouritesNav, FavouritesIcon, FavouritesLabel, _current == "favourites");
        Paint(UsedNav, UsedIcon, UsedLabel, _current == "used");
        Paint(SettingsNav, SettingsIcon, SettingsLabel, _current == "settings");
    }

    private static void Paint(Button button, FontIcon icon, TextBlock label, bool active)
    {
        try
        {
            var accent = (Brush)Application.Current.Resources["AccentFillColorDefaultBrush"];
            var normal = (Brush)Application.Current.Resources["TextFillColorPrimaryBrush"];

            button.Background = active
                ? (Brush)Application.Current.Resources["CardBackgroundFillColorDefaultBrush"]
                : new SolidColorBrush(Microsoft.UI.Colors.Transparent);

            icon.Foreground = active ? accent : normal;
            label.Foreground = active ? accent : normal;
            label.FontWeight = active
                ? Microsoft.UI.Text.FontWeights.SemiBold
                : Microsoft.UI.Text.FontWeights.Normal;
        }
        catch (Exception)
        {
            // colours that cannot be found leave the rail as it was
        }
    }
}

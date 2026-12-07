using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using ProjectArchiver.Core;
using ProjectArchiver.Design;
using ProjectArchiver.Pages;
using ProjectArchiver.Services;
using Windows.Graphics;

namespace ProjectArchiver;

public sealed partial class MainWindow : Window
{
    private bool _started;

    public MainWindow()
    {
        InitializeComponent();

        Glass.ApplyMica(this);
        ExtendTitleBar();
        SizeAndIcon();

        Words.Style(ContentFrame);
        ApplyWords();

        GridLayer.SizeChanged += (_, _) => Glass.DrawNotebook(GridLayer);
        ContentFrame.Navigated += (_, _) => Highlight();

        Activated += OnFirstActivated;

        // With a tray icon, X puts the window away and the tray's Exit is what really stops the
        // app, so a long copy is not ended by a stray click. Without one - a machine that refused
        // the icon - X has to keep meaning what it looks like it means.
        AppWindow.Closing += (_, args) =>
        {
            if (App.Quitting) return;
            if (TrayIcon.Current?.Active != true) return;

            args.Cancel = true;
            try
            {
                AppWindow.Hide();
                AppLog.Info("window: closed to the tray, still running");
            }
            catch (Exception ex)
            {
                AppLog.Warn("window: could not hide to the tray (" + ex.Message + ")");
                App.Quitting = true;
                App.Quit();
            }
        };

        Closed += (_, _) =>
        {
            if (!App.Quitting) App.Quit();
        };
    }

    private void OnFirstActivated(object sender, WindowActivatedEventArgs args)
    {
        if (_started) return;
        _started = true;
        Go(typeof(ArchivePage));
    }

    private void ExtendTitleBar()
    {
        try
        {
            ExtendsContentIntoTitleBar = true;
            SetTitleBar(AppTitleBar);

            // The window is dark on every machine, so the system's caption buttons cannot be left
            // to guess their colour from the desktop's theme.
            var bar = AppWindow.TitleBar;
            bar.ButtonBackgroundColor = Colors.Transparent;
            bar.ButtonInactiveBackgroundColor = Colors.Transparent;
            bar.ButtonForegroundColor = Colors.White;
            bar.ButtonHoverBackgroundColor = Colors.White;
            bar.ButtonHoverForegroundColor = Colors.Black;
        }
        catch (Exception ex)
        {
            AppLog.Warn("title bar: could not extend (" + ex.Message + ")");
        }
    }

    private void SizeAndIcon()
    {
        try
        {
            // Tall enough for the whole archive page, and never taller or wider than the screen it
            // opens on: a window bigger than the display hides its own footer.
            var area = Microsoft.UI.Windowing.DisplayArea
                .GetFromWindowId(AppWindow.Id, Microsoft.UI.Windowing.DisplayAreaFallback.Primary).WorkArea;
            var width = Math.Min(1180, area.Width - 40);
            var height = Math.Min(880, area.Height - 40);
            AppWindow.Resize(new SizeInt32(width, height));
        }
        catch (Exception ex)
        {
            AppLog.Warn("window: could not resize (" + ex.Message + ")");
        }

        try
        {
            var icon = Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
            if (File.Exists(icon)) AppWindow.SetIcon(icon);
        }
        catch (Exception ex)
        {
            AppLog.Warn("window: could not set the icon (" + ex.Message + ")");
        }
    }

    private void ApplyWords()
    {
        TitleLabel.Text = Words.T("brand");
        NavArchiveText.Text = Words.T("archive");
        NavRestoreText.Text = Words.T("restore");
        NavSettingsText.Text = Words.T("settings");
        NavLanguageText.Text = Words.T("language");
        Title = Words.T("app");
    }

    private void Go(Type page)
    {
        try
        {
            if (ContentFrame.CurrentSourcePageType != page) ContentFrame.Navigate(page);
            Highlight();
        }
        catch (Exception ex)
        {
            AppLog.Error("navigation: " + ex.Message);
        }
    }

    private void Highlight()
    {
        var current = ContentFrame.CurrentSourcePageType;
        Paint(NavArchive, current == typeof(ArchivePage));
        Paint(NavRestore, current == typeof(RestorePage));
        Paint(NavSettings, current == typeof(SettingsPage));
    }

    private void Paint(Button button, bool active)
    {
        if (active)
        {
            button.Background = (Brush)Application.Current.Resources["GlassRowBrush"];
            button.Foreground = (Brush)Application.Current.Resources["TextBrush"];
        }
        else
        {
            button.Background = new SolidColorBrush(Colors.Transparent);
            button.Foreground = (Brush)Application.Current.Resources["MutedBrush"];
        }
    }

    private void NavArchive_Click(object sender, RoutedEventArgs e) => Go(typeof(ArchivePage));

    private void NavRestore_Click(object sender, RoutedEventArgs e) => Go(typeof(RestorePage));

    private void NavSettings_Click(object sender, RoutedEventArgs e) => Go(typeof(SettingsPage));

    private void NavLanguage_Click(object sender, RoutedEventArgs e)
    {
        Words.Lang = Words.Rtl ? "en" : "ar";
        Words.Save();

        Words.Style(ContentFrame);
        ApplyWords();

        // The page is rebuilt so every word in it is the new language's, not half of each.
        var current = ContentFrame.CurrentSourcePageType;
        ContentFrame.Navigate(current, null, new Microsoft.UI.Xaml.Media.Animation.SuppressNavigationTransitionInfo());
    }

    // ---------- the capture pass ----------

    /// <summary>The page that is showing, so the capture pass can put it into a real state.</summary>
    public object? CurrentPage => ContentFrame.Content;

    public void CaptureGo(Type page) => Go(page);

    public void CaptureLanguage(string lang)
    {
        Words.Lang = lang;
        Words.Style(ContentFrame);
        ApplyWords();

        var current = ContentFrame.CurrentSourcePageType;
        if (current != null)
            ContentFrame.Navigate(current, null, new Microsoft.UI.Xaml.Media.Animation.SuppressNavigationTransitionInfo());
    }

    /// <summary>
    /// Lays the tree out at the size the pages are designed for. A build machine's desktop is
    /// small, so the window itself may refuse the size; the tree still gets it, and the picture
    /// is taken from the tree.
    /// </summary>
    public void CaptureSize(int width, int height)
    {
        try
        {
            // The window and the tree get the same size, clamped to the screen. Laying the tree out
            // wider than the window photographs a layout nobody can see: the picture then shows the
            // left of a page whose right edge is off screen, and a clipped heading looks like a
            // layout fault that is not there.
            var area = Microsoft.UI.Windowing.DisplayArea
                .GetFromWindowId(AppWindow.Id, Microsoft.UI.Windowing.DisplayAreaFallback.Primary).WorkArea;
            width = Math.Min(width, area.Width);
            height = Math.Min(height, area.Height);

            AppWindow.Resize(new SizeInt32(width, height));

            // The client size is read after the resize; if the window has not been shown yet it can
            // still be zero, and a tree sized to zero would photograph as an empty page.
            var client = AppWindow.ClientSize;
            if (client.Width > 0 && client.Height > 0)
            {
                RootGrid.Width = client.Width;
                RootGrid.Height = client.Height;
                RootGrid.UpdateLayout();
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("capture: the window could not be sized (" + ex.Message + ")");
        }
    }
}

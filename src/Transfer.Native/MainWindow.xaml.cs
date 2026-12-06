using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Transfer.Design;
using Transfer.Services;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;

namespace Transfer;

/// <summary>One thing the user handed over: a file or a folder, with what it weighs when it is a file.</summary>
public sealed class Chosen
{
    public string Name { get; init; } = "";
    public string Detail { get; init; } = "";
    public string Path { get; init; } = "";
    public bool IsFolder { get; init; }
}

public sealed partial class MainWindow : Window
{
    readonly AppSettings _settings;
    readonly ObservableCollection<Chosen> _items = new();
    string _dest = "";
    bool _dragging;

    public MainWindow(AppSettings settings)
    {
        _settings = settings;
        InitializeComponent();

        Title = "Transfer";
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBar);

        // The whole window takes a drop, not only the dashed box: a drop anywhere is what people do.
        Root.AllowDrop = true;
        Root.DragOver += OnDragOver;
        Root.DragLeave += OnDragLeave;
        Root.Drop += OnDrop;

        AppWindow.Closing += (_, e) =>
        {
            // The app lives in the tray: closing the window hides it, only Quit ends the app.
            if (!App.Quitting) { e.Cancel = true; SaveBounds(); AppWindow.Hide(); }
        };
        AppWindow.Changed += (_, _) => SaveBounds();

        SettingsButton.Click += (_, _) => ShowSettings(true);
        LangButton.Click += (_, _) => SwitchLanguage();

        _dest = _settings.LastDestination;
        Localization.Set(_settings.Language == "en" ? Lang.English : Lang.Arabic);
        Palette.Use(SystemTheme.IsLight);

        RestoreBounds();
        Render();
    }

    // ---------- what the language and the theme decide ----------
    public void Render()
    {
        var rtl = Localization.IsArabic;
        Root.FlowDirection = rtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        Root.Background = new SolidColorBrush(Palette.Bg);

        AppName.Text = Localization.T("app");
        AppName.Foreground = new SolidColorBrush(Palette.Text);
        AppIcon.Background = new ImageBrush { ImageSource = new BitmapImage(new Uri("ms-appx:///Assets/icon.png")) };

        Headline.Text = Localization.T("drop");
        Headline.Foreground = new SolidColorBrush(Palette.Text);
        Sub.Text = Localization.T("dropSub");
        Sub.Foreground = new SolidColorBrush(Palette.Muted);
        PickButton.Content = Localization.T("pick");
        PickButton.Background = new SolidColorBrush(Palette.Accent);
        PickButton.Foreground = new SolidColorBrush(Palette.AccentInk);
        PickFiles.Text = Localization.T("pickFiles");
        PickFolder.Text = Localization.T("pickFolder");
        DropArea.BorderBrush = new SolidColorBrush(_dragging ? Palette.Accent : Palette.Border);
        DropArea.Background = new SolidColorBrush(_dragging ? Palette.Surface : Microsoft.UI.Colors.Transparent);

        SettingsButton.Content = Localization.T("settings");
        SettingsButton.Foreground = new SolidColorBrush(Palette.Muted);
        LangButton.Content = rtl ? "EN" : "AR";

        QueueCard.BorderBrush = new SolidColorBrush(Palette.Border);
        QueueCard.Background = new SolidColorBrush(Palette.Card);
        QueueTitle.Foreground = new SolidColorBrush(Palette.Text);
        QueueTitle.Text = Localization.Items(_items.Count);
        AddButton.Content = Localization.T("pick");
        ClearButton.Content = Localization.T("clear");
        ClearButton.Foreground = new SolidColorBrush(Palette.Muted);

        DestCard.BorderBrush = new SolidColorBrush(Palette.Border);
        DestCard.Background = new SolidColorBrush(Palette.Card);
        DestLabel.Text = Localization.T("to");
        DestLabel.Foreground = new SolidColorBrush(Palette.Dim);
        DestPath.Text = string.IsNullOrEmpty(_dest) ? "—" : _dest;
        DestPath.Foreground = new SolidColorBrush(Palette.Muted);
        ChangeButton.Content = Localization.T("change");

        DropArea.Visibility = _items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        QueueCard.Visibility = _items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        DestCard.Visibility = _items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        RenderRows();
        RenderSettings();

        // Windows draws the caption buttons at one end; the drag area must not run under them.
        var inset = Math.Max(AppWindow.TitleBar.LeftInset, AppWindow.TitleBar.RightInset);
        TitleBar.Margin = rtl ? new Thickness(inset, 0, 0, 0) : new Thickness(0, 0, inset, 0);
    }

    void RenderRows()
    {
        QueueRows.Children.Clear();
        foreach (var it in _items)
        {
            var row = new Grid { Padding = new Thickness(0, 6, 0, 6) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var name = new TextBlock
            {
                Text = it.Name,
                FontSize = 13,
                TextTrimming = TextTrimming.CharacterEllipsis,
                TextWrapping = TextWrapping.NoWrap,
                Foreground = new SolidColorBrush(Palette.Text),
                FlowDirection = FlowDirection.LeftToRight
            };
            var detail = new TextBlock
            {
                Text = it.Detail,
                FontSize = 11,
                Margin = new Thickness(12, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = new SolidColorBrush(Palette.Dim)
            };
            Grid.SetColumn(detail, 1);
            row.Children.Add(name);
            row.Children.Add(detail);
            QueueRows.Children.Add(row);
        }
    }

    void RenderSettings()
    {
        SettingsSheet.Background = new SolidColorBrush(Palette.Bg);
        SettingsTitle.Text = Localization.T("settings");
        SettingsTitle.Foreground = new SolidColorBrush(Palette.Text);
        SettingsClose.Content = Localization.T("back");

        foreach (var card in new[] { SetCard1, SetCard2 })
        {
            card.Background = new SolidColorBrush(Palette.Card);
            card.BorderBrush = new SolidColorBrush(Palette.Border);
        }

        var pairs = new (TextBlock title, TextBlock sub, string tk, string sk)[]
        {
            (LogTitle, LogSub, "logTitle", "logSub"),
            (RepTitle, RepSub, "repTitle", "repSub"),
            (VerTitle, VerSub, "verTitle", "verSub"),
            (PasteTitle, PasteSub, "pasteTitle", "pasteSub"),
            (MenuTitle, MenuSub, "menuTitle", "menuSub"),
        };
        foreach (var p in pairs)
        {
            p.title.Text = Localization.T(p.tk);
            p.title.Foreground = new SolidColorBrush(Palette.Text);
            p.sub.Text = Localization.T(p.sk);
            p.sub.Foreground = new SolidColorBrush(Palette.Muted);
        }

        // The Ctrl+V switch has nothing to switch on until the engine and the hook exist.
        PasteSub.Text = Localization.T("pasteOff");
        PasteToggle.IsEnabled = false;

        LogToggle.IsOn = _settings.LogToFile;
        RepToggle.IsOn = _settings.AutoReport;
        VerToggle.IsOn = _settings.Verify;
        MenuToggle.IsOn = _settings.ContextMenu;
        PasteToggle.IsOn = false;

        ParTitle.Text = Localization.T("parTitle");
        ParTitle.Foreground = new SolidColorBrush(Palette.Text);
        ParValue.Text = _settings.Parallel.ToString();
        ParValue.Foreground = new SolidColorBrush(Palette.Accent);
        ParSub.Text = Localization.T("parSub");
        ParSub.Foreground = new SolidColorBrush(Palette.Muted);
        if (Math.Abs(ParSlider.Value - _settings.Parallel) > 0.01) ParSlider.Value = _settings.Parallel;

        LogPath.Text = System.IO.Path.Combine(AppSettings.Dir, "logs", "transfer.log");
        LogPath.Foreground = new SolidColorBrush(Palette.Dim);
    }

    // ---------- adding things ----------
    async void OnPickFiles(object sender, RoutedEventArgs e)
    {
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        var paths = await Picker.FilesAsync(hwnd, _dest);
        Add(paths);
    }

    async void OnPickFolder(object sender, RoutedEventArgs e)
    {
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        var path = await Picker.FolderAsync(hwnd, _dest);
        if (!string.IsNullOrEmpty(path)) Add(new[] { path });
    }

    void Add(IEnumerable<string> paths)
    {
        var added = false;
        foreach (var p in paths)
        {
            if (string.IsNullOrWhiteSpace(p)) continue;
            if (_items.Any(i => string.Equals(i.Path, p, StringComparison.OrdinalIgnoreCase))) continue;
            var isFolder = System.IO.Directory.Exists(p);
            _items.Add(new Chosen
            {
                Path = p,
                IsFolder = isFolder,
                Name = System.IO.Path.GetFileName(p.TrimEnd('\\', '/')) is { Length: > 0 } n ? n : p,
                Detail = isFolder ? Localization.T("folder") : Size(new System.IO.FileInfo(p).Length)
            });
            added = true;
        }
        if (added) Render();
    }

    static string Size(long bytes) =>
        bytes >= 1_000_000_000 ? $"{bytes / 1e9:0.#} GB"
        : bytes >= 1_000_000 ? $"{bytes / 1e6:0} MB"
        : $"{Math.Max(1, bytes / 1000)} KB";

    void OnClear(object sender, RoutedEventArgs e)
    {
        _items.Clear();
        Render();
    }

    async void OnChangeDestination(object sender, RoutedEventArgs e)
    {
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        var path = await Picker.FolderAsync(hwnd, _dest);
        if (string.IsNullOrEmpty(path)) return;
        _dest = path;
        _settings.LastDestination = path;
        _settings.Save();
        Render();
    }

    // ---------- the drop ----------
    void OnDragOver(object sender, DragEventArgs e)
    {
        if (!Clip.HasFiles(e)) return;
        e.AcceptedOperation = DataPackageOperation.Copy;
        if (e.DragUIOverride is { } ui)
        {
            ui.Caption = Localization.IsArabic ? "أفلت هنا" : "Drop here";
            ui.IsCaptionVisible = true;
        }
        e.Handled = true;
        if (!_dragging) { _dragging = true; Render(); }
    }

    void OnDragLeave(object sender, DragEventArgs e)
    {
        _dragging = false;
        Render();
    }

    async void OnDrop(object sender, DragEventArgs e)
    {
        _dragging = false;
        if (!Clip.HasFiles(e)) return;
        e.Handled = true;
        var paths = await Clip.PathsAsync(e);
        Add(paths);
    }

    void OnDropAreaTapped(object sender, TappedRoutedEventArgs e) => PickMenu.ShowAt(PickButton);

    // ---------- settings ----------
    void OnOpenSettings(object sender, RoutedEventArgs e) => ShowSettings(true);
    void OnCloseSettings(object sender, RoutedEventArgs e) => ShowSettings(false);

    void ShowSettings(bool on)
    {
        SettingsSheet.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (on) RenderSettings();
    }

    void OnLogToggled(object sender, RoutedEventArgs e) { _settings.LogToFile = LogToggle.IsOn; _settings.Save(); }
    void OnReportToggled(object sender, RoutedEventArgs e) { _settings.AutoReport = RepToggle.IsOn; _settings.Save(); }
    void OnVerifyToggled(object sender, RoutedEventArgs e) { _settings.Verify = VerToggle.IsOn; _settings.Save(); }
    void OnPasteToggled(object sender, RoutedEventArgs e) { }
    void OnMenuToggled(object sender, RoutedEventArgs e)
    {
        _settings.ContextMenu = MenuToggle.IsOn;
        _settings.Save();
        // Registering the entry itself is day 5 work; the choice is kept so it applies then.
    }

    void OnParallelChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (ParValue is null) return;
        _settings.Parallel = (int)Math.Round(e.NewValue);
        _settings.Save();
        ParValue.Text = _settings.Parallel.ToString();
    }

    void SwitchLanguage()
    {
        Localization.Toggle();
        _settings.Language = Localization.IsArabic ? "ar" : "en";
        _settings.Save();
        App.Icon?.Build(Localization.IsArabic ? "نقل" : "Transfer");
        Render();
    }

    // ---------- window ----------
    void RestoreBounds()
    {
        if (_settings.X == int.MinValue) return;
        var r = new RectInt32(_settings.X, _settings.Y, _settings.Width, _settings.Height);
        var visible = false;
        foreach (var d in DisplayArea.FindAll())
        {
            var w = d.WorkArea;
            var ox = Math.Min(r.X + r.Width, w.X + w.Width) - Math.Max(r.X, w.X);
            var oy = Math.Min(r.Y + r.Height, w.Y + w.Height) - Math.Max(r.Y, w.Y);
            if (ox >= 80 && oy >= 40) { visible = true; break; }
        }
        if (visible) AppWindow.MoveAndResize(r);
        else AppWindow.Resize(new SizeInt32(_settings.Width, _settings.Height));
    }

    void SaveBounds()
    {
        try
        {
            if (AppWindow.Presenter is not OverlappedPresenter p || p.State != OverlappedPresenterState.Restored) return;
            var pos = AppWindow.Position;
            var size = AppWindow.Size;
            if (size.Width < 380 || size.Height < 420) return;
            _settings.X = pos.X; _settings.Y = pos.Y;
            _settings.Width = size.Width; _settings.Height = size.Height;
            _settings.Save();
        }
        catch { }
    }

    public void ShowWindow()
    {
        AppWindow.Show();
        Activate();
    }
}

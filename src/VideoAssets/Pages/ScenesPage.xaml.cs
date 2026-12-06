using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using VideoAssets.Models;
using VideoAssets.Services;
using Windows.ApplicationModel.DataTransfer;
using Windows.Media.Core;
using Windows.System;

namespace VideoAssets.Pages;

public sealed partial class ScenesPage : Page, IPageRefresh
{
    private readonly ObservableCollection<MediaItem> _items = new();
    private string _scene = "";
    private bool _byShot = true;
    private bool _suppress;
    private bool _panelReady;
    private bool _hasProject;

    public ScenesPage()
    {
        InitializeComponent();
        Grid.ItemsSource = _items;

        SizeChanged += (_, _) => ApplyLayout();

        Loaded += (_, _) =>
        {
            Loc.Apply(this);
            Workspace.Changed += OnWorkspaceChanged;
            Workspace.Grew += OnWorkspaceGrew;
            Workspace.SearchChanged += OnSearchChanged;
            Reload();
        };
        Unloaded += (_, _) =>
        {
            Workspace.Changed -= OnWorkspaceChanged;
            Workspace.Grew -= OnWorkspaceGrew;
            Workspace.SearchChanged -= OnSearchChanged;
        };
    }

    public void Refresh() => Reload();

    private void OnWorkspaceChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(Reload);

    private void OnWorkspaceGrew(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(FillItems);

    private void OnSearchChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(() =>
    {
        FillItems();
        Motion.Reveal(Grid, 0);
    });

    // ---- layout -----------------------------------------------------------------------

    /// <summary>
    /// The page fits whatever width it is given. Before a folder is picked there are no side
    /// columns at all and the start card has the whole width. With a folder, the words panel
    /// goes away below 900 px (the Notes tab still has the same text), and the start card
    /// stacks its buttons when it would otherwise be squeezed.
    /// </summary>
    private void ApplyLayout()
    {
        var width = Body.ActualWidth > 0 ? Body.ActualWidth : ActualWidth;

        if (!_hasProject)
        {
            ScenesColumn.Visibility = Visibility.Collapsed;
            WordsColumn.Visibility = Visibility.Collapsed;
            LeftColumn.Width = new GridLength(0);
            RightColumn.Width = new GridLength(0);
            Body.ColumnSpacing = 0;
            CenterColumn.SetValue(Microsoft.UI.Xaml.Controls.Grid.ColumnProperty, 0);
            CenterColumn.SetValue(Microsoft.UI.Xaml.Controls.Grid.ColumnSpanProperty, 3);
            EmptyCard.Padding = width < 460 ? new Thickness(18, 18, 18, 16) : new Thickness(30, 28, 30, 26);
            EmptyButtons.Orientation = width < 460 ? Orientation.Vertical : Orientation.Horizontal;
            return;
        }

        var narrow = width > 0 && width < 900;
        ScenesColumn.Visibility = Visibility.Visible;
        WordsColumn.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        LeftColumn.Width = new GridLength(width > 0 && width < 560 ? 140 : 196);
        RightColumn.Width = narrow ? new GridLength(0) : new GridLength(292);
        Body.ColumnSpacing = narrow ? 12 : 16;
        CenterColumn.SetValue(Microsoft.UI.Xaml.Controls.Grid.ColumnProperty, 1);
        CenterColumn.SetValue(Microsoft.UI.Xaml.Controls.Grid.ColumnSpanProperty, 1);
    }

    // ---- loading ----------------------------------------------------------------------

    private void Reload()
    {
        try
        {
            var index = Workspace.Current;
            var projects = Workspace.Settings.Projects;
            var project = projects.FirstOrDefault(p => p.Id == Workspace.Settings.CurrentId) ?? projects.FirstOrDefault();

            // Three states, not two: no project at all (the first-run card), a project whose
            // folder is not there any more (renamed or moved outside the app), and a project
            // that can be read. The middle one used to show the first-run card, which told him
            // to choose a folder as if he had never chosen one.
            var hasList = project is not null && projects.Count > 0;
            var missingPath = hasList && !Directory.Exists(project!.Folder) ? project.Folder : null;
            var missing = missingPath is not null;
            var hasProject = hasList && !missing && index is not null;

            MissingState.Visibility = missing ? Visibility.Visible : Visibility.Collapsed;
            if (missing)
            {
                MissingTitle.Text = Loc.F("The folder for \"{0}\" is not where it was", project!.Name ?? Loc.T("this project"));
                MissingPath.Text = missingPath;
            }

            _hasProject = hasProject;
            EmptyState.Visibility = hasProject ? Visibility.Collapsed : Visibility.Visible;
            SceneList.Visibility = hasProject ? Visibility.Visible : Visibility.Collapsed;
            ScenesHead.Visibility = hasProject ? Visibility.Visible : Visibility.Collapsed;
            SceneHead.Visibility = hasProject ? Visibility.Visible : Visibility.Collapsed;
            GridScroller.Visibility = hasProject ? Visibility.Visible : Visibility.Collapsed;
            PanelStack.Visibility = hasProject ? Visibility.Visible : Visibility.Collapsed;
            SceneEmpty.Visibility = Visibility.Collapsed;
            ApplyLayout();

            if (!hasProject || index is null)
            {
                _items.Clear();
                Crumb.Text = "";
                SceneTitle.Text = "";
                SceneCounts.Text = "";
                return;
            }

            Crumb.Text = index.Name;

            var keys = index.SceneKeys();
            var rows = keys.Select(k => new SceneRow
            {
                Key = k,
                Title = Loc.Scene(k),
                Count = index.InScene(k).Count().ToString()
            }).ToList();

            var keep = string.IsNullOrEmpty(_scene) ? null : _scene;
            if (!string.IsNullOrEmpty(Workspace.PendingScene))
            {
                keep = Workspace.PendingScene;
                Workspace.PendingScene = "";
            }

            SceneList.ItemsSource = rows;
            var pick = rows.FirstOrDefault(r => r.Key == keep) ?? rows.FirstOrDefault();

            _suppress = true;
            SceneList.SelectedItem = pick;
            _suppress = false;

            if (pick is not null)
            {
                SelectScene(pick.Key);
            }
            else
            {
                _scene = "";
                _items.Clear();
                SceneTitle.Text = Loc.T("Nothing here yet");
                SceneCounts.Text = Loc.T("This folder has no media in it.");
                SceneEmpty.Visibility = Visibility.Visible;
            }
        }
        catch (Exception ex)
        {
            Log.Error("Scenes: the page could not be filled", ex);
        }
    }

    private void Scene_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppress) return;
        if (SceneList.SelectedItem is SceneRow row) SelectScene(row.Key);
    }

    private void SelectScene(string key)
    {
        Log.Info($"Scenes: scene {key}");
        _scene = key;
        FillItems();
        Motion.Reveal(Grid, 0);
        Motion.SwapIn(PanelStack, fromRight: true);
    }

    private void FillItems()
    {
        var index = Workspace.Current;
        if (index is null || string.IsNullOrEmpty(_scene)) return;

        var items = index.InScene(_scene).ToList();

        if (!string.IsNullOrEmpty(Workspace.Search))
        {
            var needle = Workspace.Search;
            items = items.Where(i => i.Name.Contains(needle, StringComparison.OrdinalIgnoreCase)).ToList();
        }
        items = _byShot
            ? items.OrderBy(i => i.ShotKey, StringComparer.OrdinalIgnoreCase)
                   .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToList()
            : items.OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToList();

        _items.Clear();
        foreach (var item in items) _items.Add(item);

        SceneTitle.Text = Loc.Scene(_scene);
        SceneCounts.Text = string.IsNullOrEmpty(Workspace.Search)
            ? Workspace.CountsFor(_scene)
            : Loc.F("{0} of {1} items match", _items.Count, index.InScene(_scene).Count());
        SceneEmpty.Visibility = _items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        LoadPanel();
    }

    // ---- the panel --------------------------------------------------------------------

    private void LoadPanel()
    {
        var index = Workspace.Current;
        if (index is null || string.IsNullOrEmpty(_scene)) return;

        var entry = index.Scene(_scene);

        _suppress = true;
        NoteBox.Text = entry.Note;
        ScriptBox.Text = entry.Script;
        ScriptScene.Text = Loc.Scene(_scene);

        var lines = entry.Script
            .Replace("\r\n", "\n")
            .Split('\n')
            .Select((text, i) => new ScriptLine { Number = (i + 1).ToString(), Text = text })
            .ToList();

        ScriptList.ItemsSource = lines;
        ScriptList.SelectedIndex = lines.Count > 1 ? 1 : 0;
        _suppress = false;
        _panelReady = true;
    }

    private void Script_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppress) return;
        Motion.SwapIn(ScriptList);
    }

    private void ScriptEdit_Click(object sender, RoutedEventArgs e)
    {
        var editing = ScriptBox.Visibility == Visibility.Visible;
        ScriptBox.Visibility = editing ? Visibility.Collapsed : Visibility.Visible;
        ScriptList.Visibility = editing ? Visibility.Visible : Visibility.Collapsed;
        ScriptEdit.Content = Loc.T(editing ? "Edit" : "Done");
        Log.Info(editing ? "Scenes: script editing closed" : "Scenes: script editing opened");

        if (!editing)
        {
            ScriptBox.Focus(FocusState.Programmatic);
        }
        else
        {
            LoadPanel();
        }
    }

    private void Script_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppress || !_panelReady) return;
        var index = Workspace.Current;
        if (index is null || string.IsNullOrEmpty(_scene)) return;

        index.Scene(_scene).Script = ScriptBox.Text;
        Workspace.Touch();
        Log.Info($"Scenes: script changed in {_scene}");
    }

    private void Note_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppress || !_panelReady) return;
        var index = Workspace.Current;
        if (index is null || string.IsNullOrEmpty(_scene)) return;

        index.Scene(_scene).Note = NoteBox.Text;
        Workspace.Touch();
        NoteSaved.Text = Loc.T("Saved automatically");
        Log.Info($"Scenes: note changed in {_scene}");
    }

    // ---- tiles ------------------------------------------------------------------------

    private void Tile_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement root || root.DataContext is not MediaItem item) return;

        try
        {
            if (root.FindName("Caption") is TextBlock caption) caption.Text = item.Name;

            if (root.FindName("DurBadge") is Border badge && root.FindName("DurText") is TextBlock dur)
            {
                badge.Visibility = item.IsVideo && !string.IsNullOrEmpty(item.DurationText)
                    ? Visibility.Visible
                    : Visibility.Collapsed;
                dur.Text = item.DurationText;
            }

            if (root.FindName("FavBadge") is Border fav)
            {
                fav.Visibility = item.Favourite ? Visibility.Visible : Visibility.Collapsed;
            }

            if (root.FindName("UsedDot") is Border used)
            {
                used.Visibility = item.Used ? Visibility.Visible : Visibility.Collapsed;
            }

            if (root.FindName("VarBadge") is Border variant && root.FindName("VarText") is TextBlock variantText)
            {
                variant.Visibility = item.Variants > 1 ? Visibility.Visible : Visibility.Collapsed;
                variantText.Text = Loc.F("{0} variants", item.Variants);
            }

            if (root.RenderTransform is not TransformGroup) Motion.Lift(root, 1.012, 2);

            if (root.FindName("Thumb") is Image thumb) _ = LoadThumbAsync(item, thumb, root);
        }
        catch (Exception ex)
        {
            Log.Warn($"Scenes: a tile could not be drawn ({ex.Message})");
        }
    }

    private async Task LoadThumbAsync(MediaItem item, Image thumb, FrameworkElement root)
    {
        try
        {
            var result = await ThumbService.GetAsync(item).ConfigureAwait(true);
            if (result.Image is null) return;

            thumb.Source = result.Image;

            if (root.FindName("Fallback") is FontIcon fallback) fallback.Visibility = Visibility.Collapsed;

            if (item.IsVideo && root.FindName("DurBadge") is Border badge && root.FindName("DurText") is TextBlock dur
                && !string.IsNullOrEmpty(item.DurationText))
            {
                badge.Visibility = Visibility.Visible;
                dur.Text = item.DurationText;
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Scenes: no picture for {item.Name} ({ex.Message})");
        }
    }

    private void Tile_Tapped(object sender, TappedRoutedEventArgs e)
    {
        if (sender is FrameworkElement root && root.DataContext is MediaItem item)
        {
            _ = ShowPreviewAsync(item);
        }
    }

    private void Tile_RightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement root || root.DataContext is not MediaItem item) return;

        var menu = new MenuFlyout();

        var fav = new MenuFlyoutItem { Text = Loc.T(item.Favourite ? "Remove from favourites" : "Add to favourites") };
        fav.Click += (_, _) =>
        {
            item.Favourite = !item.Favourite;
            Log.Info($"Scenes: favourite {(item.Favourite ? "on" : "off")} for {item.Name}");
            Workspace.Touch();
            Reload();
        };

        var used = new MenuFlyoutItem { Text = Loc.T(item.Used ? "Clear the used mark" : "Mark as used") };
        used.Click += (_, _) =>
        {
            item.Used = !item.Used;
            Log.Info($"Scenes: used {(item.Used ? "on" : "off")} for {item.Name}");
            Workspace.Touch();
            Reload();
        };

        var open = new MenuFlyoutItem { Text = Loc.T("Open in its folder") };
        open.Click += (_, _) =>
        {
            Log.Info($"Scenes: open folder of {item.Name}");
            OpenFolder(item);
        };

        var copy = new MenuFlyoutItem { Text = Loc.T("Copy the path") };
        copy.Click += async (_, _) =>
        {
            Log.Info($"Scenes: path copied for {item.Name}");
            var package = new DataPackage();
            package.SetText(item.Path);
            Clipboard.SetContent(package);
            await Task.CompletedTask;
        };

        foreach (var entry in new MenuFlyoutItem[] { fav, used, open, copy }) entry.FlowDirection = Loc.Direction;

        menu.Items.Add(fav);
        menu.Items.Add(used);
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(open);
        menu.Items.Add(copy);

        menu.ShowAt(root, e.GetPosition(root));
    }

    private void OpenFolder(MediaItem item)
    {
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
        }
        catch (Exception ex)
        {
            Log.Warn($"Scenes: the folder could not be opened ({ex.Message})");
        }
    }

    // ---- the picture, big -------------------------------------------------------------

    private async Task ShowPreviewAsync(MediaItem item)
    {
        try
        {
            Log.Info($"Scenes: preview {item.Name}");
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = item.Name,
                CloseButtonText = Loc.T("Close"),
                FlowDirection = Loc.Direction,
                Content = BuildPreview(item)
            };

            await dialog.ShowAsync();

            if (dialog.Content is MediaPlayerElement player) player.Source = null;
        }
        catch (Exception ex)
        {
            Log.Error("Scenes: the preview could not be shown", ex);
        }
    }

    private FrameworkElement BuildPreview(MediaItem item)
    {
        if (item.IsVideo)
        {
            return new MediaPlayerElement
            {
                Source = MediaSource.CreateFromUri(new Uri(item.Path)),
                AreTransportControlsEnabled = true,
                AutoPlay = false,
                Height = 460,
                MinWidth = 700
            };
        }

        var image = new Image
        {
            Source = new BitmapImage(new Uri(item.Path)),
            Stretch = Stretch.Uniform
        };

        return new ScrollViewer
        {
            Content = image,
            ZoomMode = ZoomMode.Enabled,
            MinZoomFactor = 1,
            MaxZoomFactor = 6,
            Height = 540,
            MinWidth = 760,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
    }

    // ---- the buttons ------------------------------------------------------------------

    private void Sort_Click(object sender, RoutedEventArgs e)
    {
        _byShot = !_byShot;
        SortButton.Content = Loc.T(_byShot ? "Sort: shot" : "Sort: name");
        Log.Info(_byShot ? "Scenes: sorted by shot" : "Scenes: sorted by name");
        FillItems();
        Motion.Reveal(Grid, 0);
    }

    private async void Rescan_Click(object sender, RoutedEventArgs e)
    {
        Log.Info("Scenes: read the folder again");
        await Workspace.RescanAsync();
        Reload();
    }

    // The folder moved: point the project at it again, keeping the id, the notes and the
    // favourites, and read it from the new place.
    private async void LocateFolder_Click(object sender, RoutedEventArgs e)
    {
        if (App.Main is null) return;

        Log.Info("Scenes: locate the folder");
        var id = Workspace.Settings.CurrentId;
        var folder = await Pickers.FolderAsync(App.Main);
        if (string.IsNullOrEmpty(folder)) return;

        await Workspace.RelinkAsync(id, folder);
        Reload();
    }

    private async void RemoveMissing_Click(object sender, RoutedEventArgs e)
    {
        Log.Info("Scenes: remove the missing project");
        var id = Workspace.Settings.CurrentId;
        await Workspace.RemoveConfirmedAsync(id, async project =>
        {
            var dialog = new ContentDialog
            {
                Title = Loc.T("Remove this project from the list?"),
                Content = Loc.F("\"{0}\" leaves the list. Its index file stays on the disk, so its notes and favourites are still there if you point the app at that folder again.", project?.Name ?? Loc.T("this project")),
                PrimaryButtonText = Loc.T("Remove"),
                CloseButtonText = Loc.T("Keep it"),
                DefaultButton = ContentDialogButton.Close,
                FlowDirection = Loc.Direction,
                XamlRoot = XamlRoot
            };
            return await dialog.ShowAsync() == ContentDialogResult.Primary;
        });
        Reload();
    }

    private async void ChooseFolder_Click(object sender, RoutedEventArgs e)
    {
        Log.Info("Scenes: choose a folder");
        if (App.Main is null) return;

        var folder = await Pickers.FolderAsync(App.Main);
        if (string.IsNullOrEmpty(folder)) return;

        await Workspace.AddFolderAsync(folder);
        Reload();
    }

    private async void WhatItDoes_Click(object sender, RoutedEventArgs e)
    {
        Log.Info("Scenes: what it does");
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = Loc.T("What it does"),
            CloseButtonText = Loc.T("Close"),
            FlowDirection = Loc.Direction,
            Content = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                FontSize = 12.5,
                Text = Loc.T("It reads the folder you point it at and keeps an index of it, with a note and a script for every scene, a favourite on any file, and a green mark you set yourself for the shots you already used.\n\nIt never changes anything in the folder: no renaming, no moving, no deleting. The index and the words live in your own AppData folder, and nothing is uploaded."),
            }
        };

        await dialog.ShowAsync();
    }
}

/// <summary>One row in the scene list.</summary>
public sealed class SceneRow
{
    public string Key { get; set; } = "";
    public string Title { get; set; } = "";
    public string Count { get; set; } = "";
}

/// <summary>One line of a scene's script, so a line can be picked out and read next to the frames.</summary>
public sealed class ScriptLine
{
    public string Number { get; set; } = "";
    public string Text { get; set; } = "";
}

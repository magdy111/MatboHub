using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using VideoAssets.Models;
using VideoAssets.Services;

namespace VideoAssets.Pages;

/// <summary>
/// Favourites and Used are the same page with a different mark behind it: everything he
/// starred, or everything he already used, grouped by scene so it still reads in order.
/// </summary>
public sealed partial class MarksPage : Page, IPageRefresh
{
    private string _filter = "all";

    /// <summary>What the page is showing, in the order it is showing it, so a card opens in place.</summary>
    private List<MediaItem> _shown = new();

    public MarksPage()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            Loc.Apply(this);
            Refresh();
        };
    }

    public void Refresh()
    {
        try
        {
            var used = App.MarkMode == MarksMode.Used;
            Title.Text = Loc.T(used ? "Used" : "Favourites");
            Subtitle.Text = used
                ? Loc.T("The shots you marked as already used. Nothing here is read from an edit, it is your own record.")
                : Loc.T("Everything you marked, from every scene in this project.");

            var items = used ? Workspace.Used() : Workspace.Favourites();

            if (_filter == "stills") items = items.Where(i => !i.IsVideo).ToList();
            if (_filter == "clips") items = items.Where(i => i.IsVideo).ToList();

            _shown = items.ToList();

            AllChip.Content = Loc.F("All {0}", items.Count);
            StillsChip.Content = Loc.F("Stills {0}", items.Count(i => !i.IsVideo));
            ClipsChip.Content = Loc.F("Clips {0}", items.Count(i => i.IsVideo));

            PaintChips();

            Groups.Children.Clear();
            Nothing.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            Nothing.Text = used
                ? Loc.T("Nothing marked as used yet. Right-click a tile and mark it.")
                : Loc.T("Nothing starred yet. Right-click a tile and add it to favourites.");

            var index = 0;
            foreach (var group in items.GroupBy(i => i.Scene).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
            {
                Groups.Children.Add(BuildGroup(group.Key, group.ToList(), index++));
            }
        }
        catch (Exception ex)
        {
            Log.Error("Marks: the page could not be filled", ex);
        }
    }

    private void PaintChips()
    {
        foreach (var (chip, key) in new[] { (AllChip, "all"), (StillsChip, "stills"), (ClipsChip, "clips") })
        {
            var on = _filter == key;
            chip.Background = on
                ? (Brush)Application.Current.Resources["AccentFillColorDefaultBrush"]
                : new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            chip.Foreground = on
                ? new SolidColorBrush(Microsoft.UI.Colors.White)
                : (Brush)Application.Current.Resources["TextFillColorPrimaryBrush"];
            chip.BorderThickness = on ? new Thickness(0) : new Thickness(1);
            chip.BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"];
        }
    }

    private FrameworkElement BuildGroup(string scene, List<MediaItem> items, int index)
    {
        var head = new Grid { Margin = new Thickness(0, 0, 0, 7) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var name = new TextBlock { Text = scene, FontSize = 12.5, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
        head.Children.Add(name);

        var count = new Border
        {
            Background = (Brush)Application.Current.Resources["ControlFillColorSecondaryBrush"],
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(7, 1, 7, 1),
            Margin = new Thickness(8, 0, 0, 0),
            Child = new TextBlock { Text = items.Count.ToString(), FontSize = 10 }
        };
        Grid.SetColumn(count, 1);
        head.Children.Add(count);

        var open = new Button
        {
            Content = Loc.T("Open scene"),
            FontSize = 11,
            Height = 22,
            Padding = new Thickness(8, 0, 8, 0),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderThickness = new Thickness(0)
        };
        open.Click += (_, _) =>
        {
            Log.Info($"Marks: open scene {scene}");
            App.Main?.ShowScene(scene);
        };
        Grid.SetColumn(open, 3);
        head.Children.Add(open);

        var wrap = new Grid { ColumnSpacing = 10, RowSpacing = 10 };
        for (var i = 0; i < 4; i++) wrap.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var row = 0;
        for (var i = 0; i < items.Count; i++)
        {
            if (i % 4 == 0 && i > 0) row++;
            while (wrap.RowDefinitions.Count <= row) wrap.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var tile = BuildTile(items[i]);
            Grid.SetColumn(tile, i % 4);
            Grid.SetRow(tile, row);
            wrap.Children.Add(tile);
        }

        var group = new StackPanel { Spacing = 0 };
        group.Children.Add(head);
        group.Children.Add(wrap);
        Motion.Reveal(group, index);
        return group;
    }

    private FrameworkElement BuildTile(MediaItem item)
    {
        var image = new Image { Stretch = Stretch.UniformToFill, Opacity = 0.96 };
        var fallback = new FontIcon
        {
            Glyph = item.IsVideo ? "\uE714" : "\uE91B",
            FontSize = 18,
            Opacity = 0.45,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        var caption = new TextBlock
        {
            Text = item.Name,
            FontSize = 9.8,
            Foreground = new SolidColorBrush(Microsoft.UI.Colors.White),
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(7, 0, 7, 5),
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        var shade = new Border
        {
            VerticalAlignment = VerticalAlignment.Bottom,
            Height = 42,
            Background = new LinearGradientBrush
            {
                StartPoint = new Windows.Foundation.Point(0, 0),
                EndPoint = new Windows.Foundation.Point(0, 1),
                GradientStops =
                {
                    new GradientStop { Color = Windows.UI.Color.FromArgb(0, 0, 0, 0), Offset = 0 },
                    new GradientStop { Color = Windows.UI.Color.FromArgb(179, 0, 0, 0), Offset = 1 }
                }
            }
        };

        var star = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(6),
            Width = 18,
            Height = 18,
            CornerRadius = new CornerRadius(9),
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(242, 255, 255, 255)),
            Visibility = item.Favourite ? Visibility.Visible : Visibility.Collapsed,
            Child = new FontIcon { Glyph = "\uE735", FontSize = 10, Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 184, 134, 11)) }
        };

        var usedDot = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 6, 22),
            Width = 9,
            Height = 9,
            CornerRadius = new CornerRadius(5),
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 61, 187, 124)),
            Visibility = item.Used ? Visibility.Visible : Visibility.Collapsed
        };

        var stack = new Grid();
        stack.Children.Add(image);
        stack.Children.Add(fallback);
        stack.Children.Add(shade);
        stack.Children.Add(caption);
        stack.Children.Add(star);
        stack.Children.Add(usedDot);

        var tile = new Border
        {
            Height = 104,
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
            Child = stack
        };

        // The card opens what is inside it; the group's own button is what opens the scene.
        tile.Tapped += (_, _) =>
        {
            Log.Info($"Marks: card pressed for {item.Name}");
            App.Main?.ShowViewer(_shown, _shown.IndexOf(item));
        };
        Motion.Lift(tile, 1.012, 2);

        _ = LoadThumbAsync(item, image, fallback);
        return tile;
    }

    private async Task LoadThumbAsync(MediaItem item, Image image, FontIcon fallback)
    {
        try
        {
            var result = await ThumbService.GetAsync(item).ConfigureAwait(true);
            if (result.Image is null) return;

            image.Source = result.Image;
            fallback.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            Log.Warn($"Marks: no picture for {item.Name} ({ex.Message})");
        }
    }

    private void Filter_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element && element.Tag is string key)
        {
            Log.Info($"Marks: filter {key}");
            _filter = key;
            Refresh();
        }
    }

    private async void Export_Click(object sender, RoutedEventArgs e)
    {
        Log.Info("Marks: export pressed");
        try
        {
            var used = App.MarkMode == MarksMode.Used;
            var items = used ? Workspace.Used() : Workspace.Favourites();
            if (_filter == "stills") items = items.Where(i => !i.IsVideo).ToList();
            if (_filter == "clips") items = items.Where(i => i.IsVideo).ToList();

            var text = new StringBuilder();
            text.AppendLine(Loc.T(used ? "Used" : "Favourites") + " \u2014 " + (Workspace.Current?.Name ?? Loc.T("project")));
            text.AppendLine(Loc.F("Exported {0}", DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm")));
            text.AppendLine();

            foreach (var group in items.GroupBy(i => i.Scene).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
            {
                text.AppendLine("[" + group.Key + "]");
                foreach (var item in group.OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase))
                {
                    text.AppendLine("  " + item.Name + (item.IsVideo ? "  (" + item.DurationText + ")" : ""));
                }

                text.AppendLine();
            }

            if (App.Main is null) return;

            var name = FileNames.SafeName((used ? "used" : "favourites") + "-" + (Workspace.Current?.Name ?? "project"));
            var path = await Pickers.SaveTextAsync(App.Main, name, text.ToString());
            if (!string.IsNullOrEmpty(path)) {
                Log.Info("Marks: list exported");
                Workspace.SetStatus("List saved to {0}", Path.GetFileName(path));
            }
        }
        catch (Exception ex)
        {
            Log.Error("Marks: the list could not be exported", ex);
        }
    }
}

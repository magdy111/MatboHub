using System;
using Matbo.Design;
using System.Collections.Generic;
using System.Linq;
using MatboHub.Models;
using MatboHub.Services;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace MatboHub.Pages;

/// <summary>
/// The blocks that fill the space under the app list: what is waiting to be installed, or what
/// landed on this machine most recently, and the one first-run line that says how to add an app.
/// Both are built from what the Hub actually knows; when there is nothing true to show, nothing
/// is drawn.
/// </summary>
internal static class HomeSections
{
    public static FrameworkElement? Recent(IReadOnlyList<AppRow> rows, Action<AppRow> open)
    {
        var waiting = rows.Where(r => r.HasUpdate).Take(3).ToList();
        if (waiting.Count > 0)
        {
            var lines = new List<FrameworkElement>();
            foreach (var row in waiting)
            {
                var text = string.Format(Localization.T("home.recent.row"), row.InstalledVersion, row.AvailableVersion);
                var line = Line(row.Title, text, row);
                var captured = row;
                line.PointerPressed += (_, _) => open(captured);
                lines.Add(line);
            }

            return Block(Localization.T("home.recent"), Localization.T("home.recent.sub"), lines);
        }

        var installed = InstalledStore.Load();
        if (installed.Count == 0) return null;

        var recent = new List<FrameworkElement>();
        foreach (var pair in installed.OrderByDescending(p => p.Value.InstalledAt ?? DateTimeOffset.MinValue).Take(3))
        {
            var row = rows.FirstOrDefault(r => string.Equals(r.Id, pair.Key, StringComparison.OrdinalIgnoreCase));
            var when = pair.Value.InstalledAt is { } at
                ? string.Format(Localization.T("home.recent.installedon"), at.LocalDateTime.ToString("yyyy-MM-dd"))
                : pair.Value.Version;

            var line = Line(InstalledAppsService.DisplayName(pair.Key), when, row);
            if (row is not null)
            {
                var captured = row;
                line.PointerPressed += (_, _) => open(captured);
            }

            recent.Add(line);
        }

        if (recent.Count == 0) return null;
        return Block(Localization.T("home.installed"), Localization.T("home.installed.sub"), recent);
    }

    /// <summary>
    /// The one first-run line: shown once, on the first start with no app on the machine, and
    /// never again. It is written as seen the moment it is drawn, so it cannot come back.
    /// </summary>
    public static FrameworkElement? FirstRunHint(Action openApps)
    {
        var settings = SettingsStore.Load();
        if (settings.FirstRunHintSeen) return null;
        if (InstalledStore.Load().Count > 0) return null;

        settings.FirstRunHintSeen = true;
        SettingsStore.Save(settings);

        var border = new Border
        {
            CornerRadius = new CornerRadius(Tokens.RadiusCard),
            BorderThickness = new Thickness(1),
            Padding = Tokens.CardPadding,
            Margin = Tokens.MarginTopL,
            Background = AppCard.Background(),
            BorderBrush = AppCard.Stroke()
        };

        var grid = new Grid { ColumnSpacing = Tokens.SpaceL };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var icon = new Border
        {
            Width = 34,
            Height = 34,
            CornerRadius = new CornerRadius(Tokens.RadiusButton),
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0xED, 0xEF, 0xF2)),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new FontIcon
            {
                Glyph = "\uE896",
                FontSize = Tokens.IconS,
                Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0x3C, 0x4A, 0x5A))
            }
        };
        Grid.SetColumn(icon, 0);
        grid.Children.Add(icon);

        var text = new StackPanel { Spacing = Tokens.SpaceXs, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock
        {
            Text = Localization.T("firstrun.title"),
            FontSize = Tokens.TypeTitleSize,
            FontWeight = Tokens.TypeTitleFontWeight
        });
        text.Children.Add(new TextBlock
        {
            Text = Localization.T("firstrun.body"),
            FontSize = Tokens.TypeCaptionSize,
            Opacity = 0.72,
            TextWrapping = TextWrapping.Wrap
        });
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        var button = new Button
        {
            Content = Localization.T("firstrun.open"),
            VerticalAlignment = VerticalAlignment.Center
        };
        button.Click += (_, _) => openApps();
        Grid.SetColumn(button, 2);
        grid.Children.Add(button);

        border.Child = grid;
        return border;
    }

    /// <summary>
    /// A titled row of picture cards, the way the Store's home page is built: a heading with a
    /// chevron that opens the whole list, then a row of wide pictures that moves sideways. An
    /// empty list draws nothing at all, so a section only exists when it has something in it.
    /// </summary>
    public static FrameworkElement? CardRow(string title, IReadOnlyList<AppRow> rows, Action<AppRow> open, Action seeAll, bool wide = false)
    {
        if (rows.Count == 0) return null;

        var stack = new StackPanel { Spacing = Tokens.SpaceS, Margin = Tokens.MarginTopXl };

        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        head.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = Tokens.TypeTitleSize,
            FontWeight = Tokens.TypeTitleFontWeight,
            VerticalAlignment = VerticalAlignment.Center
        });

        var chevron = new Button
        {
            Content = new FontIcon { Glyph = "\uE76C", FontSize = Tokens.IconXs },
            Padding = new Thickness(8, 2, 8, 2),
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0)),
            BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center
        };
        chevron.Click += (_, _) => seeAll();
        // An arrow on its own says nothing to a screen reader, so it is named after the row it
        // opens: "See all Updates available" is what pressing it does.
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(
            chevron, Localization.T("home.seeall") + " " + title);
        Grid.SetColumn(chevron, 1);
        head.Children.Add(chevron);
        stack.Children.Add(head);

        // Every card in a row is the same size, and the size is the card's own, not a share of
        // the window: a 4:3 rectangle in the rows under the first, and one wide card in the
        // first row. The row scrolls sideways instead of stretching its cards, so a wide window
        // shows more of them rather than fatter ones.
        var strip = new StackPanel { Orientation = Orientation.Horizontal, Spacing = Tokens.SpaceM };

        foreach (var row in rows)
        {
            // The card the rest of the Hub draws: its own shape, its own art ground, and the
            // band at a fixed height. The row used to ask CardStyles, which took the wide flag
            // and dropped it, so the width fell to the length of the description and a card with
            // a long one stretched across the window with empty space beside it.
            strip.Children.Add(AppCard.Build(row, open, wide, artStyle: wide ? AppCard.CardArt.Today : AppCard.CardArt.Art));
        }

        var scroller = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            HorizontalScrollMode = ScrollMode.Enabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollMode = ScrollMode.Disabled,
            Content = strip
        };

        stack.Children.Add(scroller);

        return stack;
    }

    /// <summary>
    /// One card: the app's own picture as a wide tile, its name under it, and a small pill with
    /// where it stands. The picture falls back to the accent tile with the app's icon in it.
    /// </summary>
    /// <summary>
    /// The block a card or a slide wears when the app has no picture of its own: a dark panel the
    /// app's own icon sits on at its own size, never the icon enlarged to fill it.
    /// </summary>
    public static LinearGradientBrush TileGradient()
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Windows.Foundation.Point(0, 0),
            EndPoint = new Windows.Foundation.Point(1, 1)
        };
        brush.GradientStops.Add(new GradientStop { Color = Palette.Border, Offset = 0 });
        brush.GradientStops.Add(new GradientStop { Color = Palette.Surface, Offset = 0.55 });
        brush.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(255, 0x22, 0x22, 0x22), Offset = 1 });
        return brush;
    }

    private static FrameworkElement Line(string title, string detail, AppRow? row)
    {
        var border = new Border
        {
            CornerRadius = new CornerRadius(Tokens.RadiusSmall),
            Padding = Tokens.ControlPadding,
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0))
        };

        var grid = new Grid { ColumnSpacing = Tokens.SpaceM };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var glyph = new FontIcon
        {
            Glyph = row?.HasUpdate == true ? "\uE895" : "\uE73E",
            FontSize = Tokens.IconS,
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = 0.75
        };
        Grid.SetColumn(glyph, 0);
        grid.Children.Add(glyph);

        var text = new StackPanel { Spacing = Tokens.SpaceXs, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = title, FontSize = Tokens.TypeTitleSize, FontWeight = Tokens.TypeTitleFontWeight });
        text.Children.Add(new TextBlock
        {
            Text = detail,
            FontSize = Tokens.TypeCaptionSize,
            Opacity = 0.7,
            TextWrapping = TextWrapping.Wrap
        });
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        border.Child = grid;
        if (row is not null) Motion.Lift(border, 1.004, 1);
        return border;
    }

    private static FrameworkElement Block(string title, string subtitle, List<FrameworkElement> lines)
    {
        var border = new Border
        {
            CornerRadius = new CornerRadius(Tokens.RadiusCard),
            BorderThickness = new Thickness(1),
            Padding = Tokens.CardPadding,
            Margin = Tokens.MarginTopXl,
            Background = AppCard.Background(),
            BorderBrush = AppCard.Stroke()
        };

        var stack = new StackPanel { Spacing = Tokens.SpaceXs };
        stack.Children.Add(new TextBlock { Text = title, FontSize = Tokens.TypeTitleSize, FontWeight = Tokens.TypeTitleFontWeight });
        stack.Children.Add(new TextBlock
        {
            Text = subtitle,
            FontSize = Tokens.TypeCaptionSize,
            Opacity = 0.7,
            Margin = new Thickness(0, 0, 0, Tokens.SpaceS)
        });

        foreach (var line in lines) stack.Children.Add(line);

        border.Child = stack;
        return border;
    }
}

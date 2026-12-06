using System;
using System.Linq;
using Matbo.Design;
using MatboHub.Models;
using MatboHub.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Text;

namespace MatboHub.Pages;

/// <summary>
/// One app, drawn as a card. Built in code rather than a template so the two pages that
/// show cards look identical without carrying two copies of the same XAML.
/// </summary>
internal static class AppCard
{
    private static readonly (Microsoft.UI.Xaml.Media.LinearGradientBrush brush, string glyph)[] Looks =
    {
        (Gradient("#F08A4B", "#D2501C"), "\uE7B8"),
        (Gradient("#3DBB7C", "#1D7A48"), "\uE8B7"),
        (Gradient("#8B6CF6", "#5A3ED0"), "\uE8D6")
    };

    public static FrameworkElement Build(AppRow row, Action<AppRow> open)
    {
        // A Button, so the card is reachable with the keyboard: it takes focus, Enter and Space
        // open the app, and the focus ring is drawn here instead of the dotted default.
        // The shelf: the tile is a field taken from the app's own icon, the same field the Home
        // card wears, so one app looks like one app wherever it appears. An icon with no colour
        // in it keeps the neutral field and the hairline edge instead of a made-up tint.
        var shelf = CardStyles.Current == CardStyle.Shelf;
        var neutralEdge = shelf
            ? new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0x3C, 0x3C, 0x3C))
            : Stroke();

        var border = new Button
        {
            CornerRadius = new CornerRadius(Tokens.RadiusCard),
            BorderThickness = new Thickness(1),
            Padding = Tokens.CardPadding,
            Background = shelf ? HomeSections.TileGradient() : Background(),
            BorderBrush = neutralEdge,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            UseSystemFocusVisuals = false
        };

        if (shelf) IconPalette.Apply(border, row);

        var grid = new Grid { ColumnSpacing = Tokens.SpaceM };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var icon = Icon(row);
        Grid.SetColumn(icon, 0);
        grid.Children.Add(icon);

        var text = new StackPanel { Spacing = Tokens.SpaceXs, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock
        {
            Text = row.Title,
            FontSize = Tokens.TypeTitleSize,
            FontWeight = Tokens.TypeTitleFontWeight,
            TextWrapping = TextWrapping.Wrap,
            Foreground = shelf
                ? (Brush)new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0xF2, 0xF0, 0xED))
                : null
        });
        text.Children.Add(new TextBlock
        {
            Text = StateLine(row),
            FontSize = Tokens.TypeBodySize,
            Opacity = 0.72,
            TextWrapping = TextWrapping.Wrap,
            Foreground = shelf
                ? (Brush)new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0xD8, 0xD4, 0xCE))
                : null
        });
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        var install = new CardInstall(row);

        // A button only exists when there is something behind it: a build to install, or an
        // app that is on the machine and can be opened. A placeholder entry gets no button.
        if (row.CanInstall || !string.IsNullOrEmpty(row.InstalledVersion))
        {
            var button = new Button
            {
                Content = ActionLabel(row),
                MinWidth = 96,
                VerticalAlignment = VerticalAlignment.Center
            };

            // One primary treatment in the whole Hub: white on the dark shell with dark ink on
            // it, the same button the app page's hero carries. A tile used to wear the accent
            // instead, which made two different primary buttons for the same action.
            if (row.HasUpdate || string.IsNullOrEmpty(row.InstalledVersion))
            {
                button.Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0xFF, 0xFF, 0xFF));
                button.Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0x1B, 0x1B, 0x1B));
                button.BorderBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0xFF, 0xFF, 0xFF));
            }

            // The button installs where it is: the card shows the transfer instead of taking
            // him to the app's page. Tapping the rest of the card still opens the app.
            button.Click += (_, _) => StartInstall(row, open);

            Grid.SetColumn(button, 2);
            grid.Children.Add(button);

            // A transfer for this app is already running - started here, on the app page, or by
            // the Hub itself - so the card wears the progress instead of the button.
            if (CardInstall.IsComingDown(row.Id))
            {
                button.Visibility = Visibility.Collapsed;
                install.Show();
            }
        }

        var stack = new StackPanel();
        stack.Children.Add(grid);
        stack.Children.Add(install.Panel);

        border.Content = stack;
        // A press on the card's own button is not a press on the card: the button installs,
        // or cancels, and the app page stays shut.
        border.Click += (_, args) =>
        {
            if (CameFromButton(args.OriginalSource, border)) return;
            open(row);
        };

        // The lift under the pointer and the give on press, the same movement the Store uses,
        // a touch stronger than the other surfaces so the whole card answers. Nothing waits on
        // it: the click opens the app first.
        Motion.Lift(border, 1.02, 3);

        // Focus is deliberate: a two-pixel accent edge, not the dotted outline, and it goes back
        // to the card's own edge when focus leaves.
        border.GotFocus += (_, _) =>
        {
            border.BorderThickness = new Thickness(2);
            border.BorderBrush = Accent();
        };
        border.LostFocus += (_, _) =>
        {
            border.BorderThickness = new Thickness(1);
            border.BorderBrush = neutralEdge;
        };

        return border;
    }

    /// <summary>
    /// Whether the click started on a button inside the card. A card is itself a button, so its
    /// own controls have to be recognised before the card treats the press as "open the app".
    /// </summary>
    private static bool CameFromButton(object? source, DependencyObject stopAt)
    {
        var node = source as DependencyObject;
        while (node is not null && !ReferenceEquals(node, stopAt))
        {
            if (node is Button) return true;
            node = VisualTreeHelper.GetParent(node);
        }

        return false;
    }

    /// <summary>
    /// Pressing Install on a card or a tile: the download and the install run from here, and the
    /// card turns into the progress strip while they do. When there is nothing to install from
    /// - no release the Hub can read - the app's page is where the reason is, so the press goes
    /// there instead of doing nothing.
    /// </summary>
    private static void StartInstall(AppRow row, Action<AppRow> open)
    {
        var entry = AppRegistry.All.FirstOrDefault(e => string.Equals(e.Id, row.Id, StringComparison.OrdinalIgnoreCase));
        var release = entry is null ? null : ReleasesClient.CachedFor(entry, App.Updates.Channel)?.Release;
        var asset = entry is null || release is null ? null : release.AppAsset(entry.Id);

        if (entry is null || release is null || asset is null)
        {
            Log.Info($"Card: nothing to install for {row.Id}, opening its page instead");
            open(row);
            return;
        }

        Log.Info($"Card: installing {entry.Id} {release.Version} from the card");
        _ = InstallFlow.RunAsync(entry, release, asset);

        // The card is redrawn from the transfer's own state, so it shows the strip from the
        // first frame instead of waiting for the next progress tick.
        App.Main?.DispatcherQueue?.TryEnqueue(ShellState.RaiseChanged);
    }

    /// <summary>
    /// The panel surface, so a plain panel can sit next to a card and look the same. It is the
    /// neutral the shelf uses, not a theme lookup: the shell is pinned dark, and a looked-up
    /// card brush came back light on a dark page, which left white text on a pale panel.
    /// </summary>
    public static Brush Background() => new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0x26, 0x26, 0x26));

    /// <summary>The panel edge, matching <see cref="Background"/>.</summary>
    public static Brush Stroke() => new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0x3C, 0x3C, 0x3C));

    public static string ActionLabel(AppRow row)
    {
        if (row.HasUpdate) return Localization.T("action.update");
        if (!string.IsNullOrEmpty(row.InstalledVersion)) return Localization.T("action.open");
        return Localization.T("action.install");
    }

    public static string StateLine(AppRow row)
    {
        if (row.HasUpdate)
        {
            return $"{Localization.T("state.updateavailable")} · {row.InstalledVersion} → {row.AvailableVersion}";
        }

        if (!string.IsNullOrEmpty(row.InstalledVersion))
        {
            return $"{Localization.T("state.uptodate")} · {row.InstalledVersion}";
        }

        if (!string.IsNullOrEmpty(row.AvailableVersion))
        {
            return $"{Localization.T("state.notinstalled")} · {row.AvailableVersion}";
        }

        return Localization.T("state.notavailable");
    }

    private static FrameworkElement Icon(AppRow row)
    {
        var look = Looks[(row.Id.GetHashCode() & 0x7FFFFFFF) % Looks.Length];

        var host = new Border
        {
            Width = 46,
            Height = 46,
            CornerRadius = new CornerRadius(Tokens.RadiusCard),
            Background = look.brush,
            VerticalAlignment = VerticalAlignment.Center,
            Child = new FontIcon
            {
                Glyph = look.glyph,
                FontSize = Tokens.IconM,
                Foreground = new SolidColorBrush(Microsoft.UI.Colors.White)
            }
        };

        // The drawn glyph stays until a real icon arrives, and stays for good if there is none.
        AppIcons.Fill(host, row);
        return host;
    }

    private static LinearGradientBrush Gradient(string from, string to)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Windows.Foundation.Point(0, 0),
            EndPoint = new Windows.Foundation.Point(1, 1)
        };
        brush.GradientStops.Add(new GradientStop { Color = Parse(from), Offset = 0 });
        brush.GradientStops.Add(new GradientStop { Color = Parse(to), Offset = 1 });
        return brush;
    }

    private static Windows.UI.Color Parse(string hex) => Windows.UI.Color.FromArgb(
        255,
        Convert.ToByte(hex.Substring(1, 2), 16),
        Convert.ToByte(hex.Substring(3, 2), 16),
        Convert.ToByte(hex.Substring(5, 2), 16));

    /// <summary>The accent edge the focus ring uses.</summary>
    private static Brush Accent() => Brush("AccentFillColorDefaultBrush", "AccentFillColorDefaultBrush");

    private static Brush Brush(string key, string fallbackKey)
    {
        if (Application.Current.Resources.TryGetValue(key, out var value) && value is Brush brush) return brush;
        if (Application.Current.Resources.TryGetValue(fallbackKey, out var other) && other is Brush fallback) return fallback;
        return new SolidColorBrush(Microsoft.UI.Colors.Transparent);
    }
}

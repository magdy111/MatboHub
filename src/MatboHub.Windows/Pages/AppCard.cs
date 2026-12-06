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

    /// <summary>
    /// The card's two shapes. The square one is what every row under the first wears: a 4:3
    /// rectangle, fixed, so no two cards in a row can disagree about their height. The wide one
    /// is the first row's own treatment and is deliberately a different shape.
    /// </summary>
    public const double SquareWidth = 300;
    public const double SquareHeight = 225;
    public const double WideWidth = 640;
    public const double WideHeight = 200;

    /// <summary>The band at the bottom of a card: a fixed height, the same on every card.</summary>
    private const double BandHeight = 74;

    public static FrameworkElement Build(AppRow row, Action<AppRow> open, bool wide = false)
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
            // Without this the art collapses to the band's own height and sits centred, which
            // draws the band as a strip through the middle with art above and below it.
            VerticalContentAlignment = VerticalAlignment.Stretch,
            UseSystemFocusVisuals = false
        };

        if (shelf) IconPalette.Apply(border, row);

        // The shape is fixed here, not left to the picture inside: a card is 4:3 in the rows
        // under the first, and the first row's card is wide on purpose.
        border.Width = wide ? WideWidth : SquareWidth;
        border.Height = wide ? WideHeight : SquareHeight;
        border.Padding = new Thickness(0);
        border.CornerRadius = new CornerRadius(Tokens.RadiusCard);

        var grid = new Grid { ColumnSpacing = Tokens.SpaceM };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var icon = Icon(row);
        Grid.SetColumn(icon, 0);
        grid.Children.Add(icon);

        // The words inside the band are sized from the card's own width, and they stay on one
        // line each: a name that wraps and a state line that runs past the card's edge are both
        // worse than a name that ends in an ellipsis. Nothing in a card is cut off by its edge.
        var nameSize = wide ? 22.0 : 16.0;
        var lineSize = wide ? 13.0 : 12.0;

        var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock
        {
            Text = row.Title,
            FontSize = nameSize,
            FontWeight = Tokens.TypeTitleFontWeight,
            TextWrapping = TextWrapping.NoWrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 1,
            Foreground = shelf
                ? (Brush)new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0xF2, 0xF0, 0xED))
                : null
        });
        text.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(row.Description) ? StateLine(row) : row.Description,
            FontSize = lineSize,
            Opacity = 0.72,
            TextWrapping = TextWrapping.NoWrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 1,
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
            // The action is the last thing to take room and it takes as little as it can: a
            // compact pill, so the band's width goes to the words and a description fits whole
            // beside it instead of ending in an ellipsis. What he presses is bigger than what he
            // sees: the button around the pill keeps a comfortable target at 100 and at 200
            // percent scaling while the pill itself stays quiet.
            var label = new TextBlock
            {
                Text = ActionLabel(row),
                FontSize = wide ? 13 : 11
            };

            var pill = new Border
            {
                CornerRadius = new CornerRadius(Tokens.RadiusChip),
                Padding = wide ? new Thickness(12, 5, 12, 5) : new Thickness(9, 3, 9, 3),
                BorderThickness = new Thickness(1),
                VerticalAlignment = VerticalAlignment.Center,
                Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0x2D, 0x2D, 0x2D)),
                BorderBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0x48, 0x48, 0x48)),
                Child = label
            };

            // One primary treatment in the whole Hub: white on the dark shell with dark ink on
            // it, the same button the app page's hero carries. A tile used to wear the accent
            // instead, which made two different primary buttons for the same action.
            if (row.HasUpdate || string.IsNullOrEmpty(row.InstalledVersion))
            {
                pill.Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0xFF, 0xFF, 0xFF));
                pill.BorderBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0xFF, 0xFF, 0xFF));
                label.Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0x1B, 0x1B, 0x1B));
            }
            else
            {
                label.Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0xF2, 0xF0, 0xED));
            }

            var button = new Button
            {
                Content = pill,
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(6, 4, 6, 4),
                MinWidth = wide ? 76 : 56,
                MinHeight = 40,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };

            // The frame is there to be pressed, not to be seen. Without this the shell's own
            // button states paint a grey box of their own around the pill under the pointer.
            foreach (var state in new[]
                     {
                         "ButtonBackgroundPointerOver", "ButtonBackgroundPressed",
                         "ButtonBorderBrushPointerOver", "ButtonBorderBrushPressed"
                     })
            {
                button.Resources[state] = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            }

            // The button installs where it is: the card shows the transfer instead of taking
            // him to the app's page. Tapping the rest of the card still opens the app.
            button.Click += (_, _) => RunPrimary(row, open);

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

        // The card is art first: a ground drawn at the card's own size from the app's own
        // colours, then a band of fixed height at the bottom that carries the icon, the name
        // and the action. The band is a constant - same height, same gradient, same place on
        // every card - so the words never depend on what the art happens to be doing.
        var art = new Grid();

        // The art is the app's own colour, taken from its icon, the same way the shelf tiles
        // take theirs. The hash-picked ground it used to wear painted every card the same warm
        // orange whatever app it was, which is the opposite of one card per app.
        var ground = new Border
        {
            CornerRadius = new CornerRadius(Tokens.RadiusCard),
            Background = ArtGround(row)
        };
        IconPalette.Apply(ground, row);
        art.Children.Add(ground);

        var band = new Grid { Height = BandHeight, VerticalAlignment = VerticalAlignment.Bottom, Padding = new Thickness(14, 0, 14, 0) };
        band.Background = BandScrim();
        band.Children.Add(grid);

        art.Children.Add(band);

        // The transfer strip, when this app is coming down, sits over the band rather than
        // pushing the card taller: the card's shape is fixed.
        install.Panel.VerticalAlignment = VerticalAlignment.Bottom;
        art.Children.Add(install.Panel);

        border.Content = art;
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
    /// <summary>
    /// The one action a card's button performs, on every surface that draws it: open the app when
    /// it is here and current, install or update when there is a build to take, and the app's page
    /// when there is nothing on this machine to open. A button that says Open has to open.
    /// </summary>
    public static void RunPrimary(AppRow row, Action<AppRow> open)
    {
        if (!row.HasUpdate && !string.IsNullOrEmpty(row.InstalledVersion))
        {
            if (InstallService.OpenInstalled(row.Id, out var openError))
            {
                return;
            }

            Log.Warn($"Card: {row.Id} is listed as installed but nothing opened ({openError}); showing its page");
            open(row);
            return;
        }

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

    /// <summary>
    /// The ground of a card, taken from the app's own icon: two stops from its palette and a
    /// dark third, drawn as a gradient so it is made for whatever size the card is rather than
    /// scaled down from a bigger picture.
    /// </summary>
    private static Brush ArtGround(AppRow row)
    {
        var (light, deep) = Palette(row);
        var brush = new LinearGradientBrush
        {
            StartPoint = new Windows.Foundation.Point(0, 0),
            EndPoint = new Windows.Foundation.Point(1, 1)
        };
        brush.GradientStops.Add(new GradientStop { Color = light, Offset = 0 });
        brush.GradientStops.Add(new GradientStop { Color = deep, Offset = 0.62 });
        brush.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(255, 0x1A, 0x1A, 0x1D), Offset = 1 });
        return brush;
    }

    /// <summary>One soft bloom of the app's colour, so the ground has a light source.</summary>
    private static Brush Bloom(AppRow row)
    {
        var (light, _) = Palette(row);
        var brush = new RadialGradientBrush
        {
            Center = new Windows.Foundation.Point(0.24, 0.28),
            GradientOrigin = new Windows.Foundation.Point(0.24, 0.28),
            RadiusX = 0.62,
            RadiusY = 0.9
        };
        brush.GradientStops.Add(new GradientStop
        {
            Color = Windows.UI.Color.FromArgb(150, light.R, light.G, light.B),
            Offset = 0
        });
        brush.GradientStops.Add(new GradientStop
        {
            Color = Windows.UI.Color.FromArgb(0, light.R, light.G, light.B),
            Offset = 1
        });
        return brush;
    }

    /// <summary>
    /// The band: a fixed-height scrim, darkest at its bottom edge, the same on every card. It is
    /// what makes the words legible by construction instead of by luck with the art.
    /// </summary>
    private static Brush BandScrim()
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Windows.Foundation.Point(0, 0),
            EndPoint = new Windows.Foundation.Point(0, 1)
        };
        brush.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(0, 6, 6, 8), Offset = 0 });
        brush.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(190, 6, 6, 8), Offset = 0.45 });
        brush.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(235, 6, 6, 8), Offset = 1 });
        return brush;
    }

    /// <summary>The two colours an app's card is built from. Neutral when the icon has no colour.</summary>
    private static (Windows.UI.Color light, Windows.UI.Color deep) Palette(AppRow row)
    {
        var look = Looks[(row.Id.GetHashCode() & 0x7FFFFFFF) % Looks.Length];
        var stops = look.brush.GradientStops;
        var light = stops.Count > 0 ? stops[0].Color : Windows.UI.Color.FromArgb(255, 0x3A, 0x3A, 0x3A);
        var deep = stops.Count > 1 ? stops[1].Color : light;
        return (light, deep);
    }
}

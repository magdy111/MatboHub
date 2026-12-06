using System;
using Matbo.Design;
using MatboHub.Models;
using MatboHub.Services;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace MatboHub.Pages;

/// <summary>Which card the Home rows wear. The capture mode renders each one.</summary>
public enum CardStyle
{
    /// <summary>What the Hub ships today, until a treatment is chosen.</summary>
    Classic,

    /// <summary>A light paper plate: the icon is the brightest thing on the screen.</summary>
    Plate,

    /// <summary>A dark window with the icon standing in front of it.</summary>
    Window,

    /// <summary>A wide tile whose field is the colour of the app's own icon.</summary>
    Shelf
}

/// <summary>
/// The three card treatments, built from the same parts so they can be judged against each
/// other: the app's icon at a size worth looking at, the name, one quiet line about the app,
/// and where it stands. Nothing here is artwork - every colour comes either from the design
/// tokens or from the app's own icon.
/// </summary>
public static class CardStyles
{
    /// <summary>The treatment the Home rows use. The capture mode sets it before each shot.</summary>
    public static CardStyle Current { get; set; } = CardStyle.Shelf;

    private static readonly Color PlateSurface = Color.FromArgb(255, 0xF4, 0xEF, 0xE6);
    private static readonly Color PlateInk = Color.FromArgb(255, 0x16, 0x14, 0x11);
    private static readonly Color PlateQuiet = Color.FromArgb(255, 0x5E, 0x58, 0x4E);
    private static readonly Color DarkSurface = Color.FromArgb(255, 0x26, 0x26, 0x26);
    private static readonly Color DarkEdge = Color.FromArgb(255, 0x3C, 0x3C, 0x3C);
    private static readonly Color DarkInk = Color.FromArgb(255, 0xF2, 0xF0, 0xED);
    private static readonly Color DarkQuiet = Color.FromArgb(255, 0xA6, 0xA2, 0x9C);

    public static FrameworkElement Build(AppRow row, Action<AppRow> open, bool wide = false)
    {
        var card = Current switch
        {
            CardStyle.Plate => Card(row, open, CardStyle.Plate),
            CardStyle.Window => Card(row, open, CardStyle.Window),
            CardStyle.Shelf => Card(row, open, CardStyle.Shelf),
            _ => Classic(row, open)
        };

        return card;
    }

    private static FrameworkElement Classic(AppRow row, Action<AppRow> open) => HomeSections.PictureCard(row, open);

    private static FrameworkElement Card(AppRow row, Action<AppRow> open, CardStyle style)
    {
        var (label, pillBackColor, pillForeColor) = HomeSections.Pill(row);

        var plate = style == CardStyle.Plate;
        var shelf = style == CardStyle.Shelf;

        var iconSize = style switch
        {
            CardStyle.Plate => 96.0,
            CardStyle.Window => 112.0,
            _ => 76.0
        };

        var icon = new Border
        {
            Width = iconSize,
            Height = iconSize,
            VerticalAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush(Colors.Transparent),
            Margin = style == CardStyle.Window ? new Thickness(-6, 0, 0, 0) : new Thickness(0)
        };
        AppIcons.Fill(icon, row);

        var name = new TextBlock
        {
            Text = row.Title,
            FontSize = plate ? 24 : 22,
            FontWeight = FontWeights.SemiBold,
            MaxLines = 1,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = new SolidColorBrush(plate ? PlateInk : DarkInk)
        };

        var meta = new TextBlock
        {
            Text = row.Description,
            FontSize = 13,
            MaxLines = 2,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = new SolidColorBrush(plate ? PlateQuiet : DarkQuiet)
        };

        var words = new StackPanel
        {
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(style == CardStyle.Window ? 18 : 16, 0, 12, 0)
        };
        words.Children.Add(name);

        if (style == CardStyle.Window)
        {
            // The rule under the name: the one accent in the card, and it grows on hover.
            words.Children.Add(new Border
            {
                Width = 44,
                Height = 2,
                CornerRadius = new CornerRadius(1),
                HorizontalAlignment = HorizontalAlignment.Left,
                Background = new SolidColorBrush(Color.FromArgb(255, 0xC8, 0x70, 0x3D))
            });
        }

        words.Children.Add(meta);

        var pill = new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10, 4, 10, 4),
            Background = new SolidColorBrush(pillBackColor),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = label,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(pillForeColor)
            }
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        Grid.SetColumn(icon, 0);
        Grid.SetColumn(words, 1);
        Grid.SetColumn(pill, 2);
        grid.Children.Add(icon);
        grid.Children.Add(words);
        grid.Children.Add(pill);

        var card = new Border
        {
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(20, 18, 20, 18),
            Height = 168,
            Background = new SolidColorBrush(plate ? PlateSurface : DarkSurface),
            BorderThickness = new Thickness(style == CardStyle.Window ? 1 : 0),
            BorderBrush = new SolidColorBrush(DarkEdge),
            Child = grid
        };

        if (shelf)
        {
            // The field is the app's own colour, read from its icon. Until that arrives the
            // card wears the neutral tile, so it is never a blank rectangle.
            card.Background = HomeSections.TileGradient();
            IconPalette.Apply(card, row);
        }

        Motion.Lift(card, 1.008, 3);

        card.PointerPressed += (_, _) => open(row);
        return card;
    }
}

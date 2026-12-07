using System;
using System.Globalization;
using System.Threading.Tasks;
using Matbo.Design;
using MatboHub.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI;

namespace MatboHub.Services;

/// <summary>
/// The picture on a card, when the catalog points at one. Each app's art is drawn once, kept in
/// the repository next to its icon, and fetched the same way the icon is: cached on disk, so a
/// machine that is offline shows the card it saw last time.
///
/// A card whose picture is missing, or cannot be fetched, is the card the Hub draws. That is the
/// fallback rather than an error, so a repository that is unreachable or a file that is not there
/// yet costs the picture and nothing else.
/// </summary>
public static class CardPicture
{
    public static void Fill(Border host, AppRow row, bool wide)
    {
        // A card is never a blank shape, not even for the moment a picture takes to arrive.
        // The app's own letter is laid on the neutral field here and now, before anything is
        // awaited, so a picture that is slow, missing or unreachable costs the picture and not
        // the card: there is always a tile with the app on it, and the art replaces the tile
        // the moment it lands.
        Tile(host, row, wide);
        _ = FillAsync(host, row, wide);
    }

    private static void Tile(Border host, AppRow row, bool wide)
    {
        host.Background = Field();
        host.Child = new TextBlock
        {
            Text = Mark(row),
            FontSize = wide ? 96 : 64,
            FontWeight = Tokens.TypeTitleFontWeight,
            Foreground = new SolidColorBrush(Color.FromArgb(255, 0x8E, 0x8E, 0x96)),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };
    }

    /// <summary>The one character a tile wears: the first of the app's name, or of its id when
    /// the name has not arrived yet. A whole grapheme, so a letter outside the basic plane is
    /// never cut in half.</summary>
    private static string Mark(AppRow row)
    {
        var name = string.IsNullOrWhiteSpace(row.Title) ? row.Id : row.Title;
        name = (name ?? "").Trim();
        if (name.Length == 0) return "?";

        try
        {
            return StringInfo.GetNextTextElement(name).ToUpperInvariant();
        }
        catch (Exception)
        {
            return name[..1].ToUpperInvariant();
        }
    }

    /// <summary>The neutral field the tile stands on, the same three tones the shelf's tiles use
    /// so a card that is still arriving belongs to the same surface as the rest.</summary>
    private static LinearGradientBrush Field()
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 1)
        };
        brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(255, 0x3A, 0x3A, 0x3A), Offset = 0 });
        brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(255, 0x2A, 0x2A, 0x2A), Offset = 0.55 });
        brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(255, 0x22, 0x22, 0x22), Offset = 1 });
        return brush;
    }

    private static async Task FillAsync(Border host, AppRow row, bool wide)
    {
        var url = wide ? row.HeroCardUrl : row.CardUrl;
        if (string.IsNullOrWhiteSpace(url))
        {
            TodayArt.Fill(host, row, wide);
            return;
        }

        var picture = await AppIcons.ImageForAsync(row.Id + (wide ? "-hero" : "-card"), url);
        if (picture is null)
        {
            TodayArt.Fill(host, row, wide);
            return;
        }

        host.Child = new Image
        {
            Source = picture,
            Stretch = Stretch.UniformToFill,
            IsHitTestVisible = false
        };
    }
}

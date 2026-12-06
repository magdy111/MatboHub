using System;
using System.Threading.Tasks;
using MatboHub.Models;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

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
        _ = FillAsync(host, row, wide);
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

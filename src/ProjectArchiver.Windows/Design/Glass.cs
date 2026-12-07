using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using ProjectArchiver.Core;
using Windows.UI;

namespace ProjectArchiver.Design;

/// <summary>
/// The two pieces of glass the app actually gets from Windows, and the one thing it draws itself.
///
/// Mica is the window's backdrop: Windows blurs and tints the desktop wallpaper behind the window.
/// Acrylic is the cards and the sidebar (it lives in Tokens.xaml): it blurs what is behind the
/// element inside this window, so over Mica it carries the wallpaper's colour up into the card.
/// Neither one refracts, follows the pointer, or samples another window; the mockup's honest notes
/// say so, and this is the same trade the rest of the Hub makes.
/// </summary>
public static class Glass
{
    public static void ApplyMica(Window window)
    {
        try
        {
            window.SystemBackdrop = new MicaBackdrop { Kind = MicaKind.BaseAlt };
        }
        catch (Exception ex)
        {
            // A machine that cannot do Mica gets the flat page colour instead. Every card already
            // has a fallback colour, so the app still looks like itself with no blur at all.
            AppLog.Warn("backdrop: Mica unavailable (" + ex.Message + ")");
        }
    }

    /// <summary>
    /// The notebook grid from the Mac app, drawn over the glass so the lines stay crisp while the
    /// surface under them is soft. It is the app's own mark, not part of any Windows material.
    /// </summary>
    public static void DrawNotebook(Canvas canvas, double spacing = 26)
    {
        canvas.Children.Clear();
        double width = canvas.ActualWidth, height = canvas.ActualHeight;
        if (width <= 0 || height <= 0) return;

        var ink = new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF));
        for (double x = spacing; x < width; x += spacing)
            canvas.Children.Add(new Line { X1 = x, Y1 = 0, X2 = x, Y2 = height, Stroke = ink, StrokeThickness = 1 });
        for (double y = spacing; y < height; y += spacing)
            canvas.Children.Add(new Line { X1 = 0, Y1 = y, X2 = width, Y2 = y, Stroke = ink, StrokeThickness = 1 });
    }
}

using System;
using System.Threading.Tasks;
using MatboHub.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;

namespace MatboHub.Services;

/// <summary>
/// The artwork that fills a card edge to edge, in the shape of a store's "Today" card: a deep
/// field washed with the app's own colour, the app's mark large in the light, a printed dot
/// texture over the whole thing and the corners sinking into shadow. The picture is the card
/// rather than a plate laid on it, and every part of it is vector or the app's own icon, so
/// nothing turns to soup at 200 percent.
/// </summary>
public static class TodayArt
{
    private const double W = 300;
    private const double H = 225;

    public static void Fill(Border host, AppRow row, bool wide)
    {
        _ = BuildAsync(host, row, wide);
    }

    private static async Task BuildAsync(Border host, AppRow row, bool wide)
    {
        try
        {
            var colour = await IconColours.OfAsync(row) ?? Color.FromArgb(255, 0x3A, 0x3A, 0x42);
            host.Child = Compose(row, colour, wide);
        }
        catch (Exception ex)
        {
            Log.Warn($"Today: {row.Id} could not be composed ({ex.Message})");
        }
    }

    private static FrameworkElement Compose(AppRow row, Color colour, bool wide)
    {
        var w = wide ? 640 : W;
        var h = wide ? 200 : H;
        var canvas = new Canvas { Width = w, Height = h, IsHitTestVisible = false };

        // The field: the app's colour at the top left falling into near-black, so the card has a
        // light source and a shadow instead of a flat tint.
        var deep = PosterArt.Lift(colour, 0.30);
        var wash = new Rectangle { Width = w, Height = h };
        var washFill = new LinearGradientBrush { StartPoint = new Point(0.1, 0), EndPoint = new Point(0.9, 1) };
        washFill.GradientStops.Add(new GradientStop { Color = Color.FromArgb(255, PosterArt.Lift(colour, 0.78).R, PosterArt.Lift(colour, 0.78).G, PosterArt.Lift(colour, 0.78).B), Offset = 0 });
        washFill.GradientStops.Add(new GradientStop { Color = Color.FromArgb(255, colour.R, colour.G, colour.B), Offset = 0.42 });
        washFill.GradientStops.Add(new GradientStop { Color = Color.FromArgb(255, deep.R, deep.G, deep.B), Offset = 1 });
        wash.Fill = washFill;
        canvas.Children.Add(wash);

        // The light the mark sits in.
        var glow = new Ellipse { Width = wide ? 420 : 300, Height = wide ? 420 : 300 };
        var glowFill = new RadialGradientBrush
        {
            Center = new Point(0.5, 0.5),
            GradientOrigin = new Point(0.5, 0.5),
            RadiusX = 0.5,
            RadiusY = 0.5
        };
        var light = PosterArt.Lift(colour, 1.35);
        glowFill.GradientStops.Add(new GradientStop { Color = Color.FromArgb(150, light.R, light.G, light.B), Offset = 0 });
        glowFill.GradientStops.Add(new GradientStop { Color = Color.FromArgb(50, light.R, light.G, light.B), Offset = 0.55 });
        glowFill.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0, light.R, light.G, light.B), Offset = 1 });
        glow.Fill = glowFill;
        Canvas.SetLeft(glow, wide ? w - 300 : (w - 300) / 2);
        Canvas.SetTop(glow, -60);
        canvas.Children.Add(glow);

        // The mark, large, in the light. It is the one picture we have of an app, so it is the
        // picture on the card - not a shape standing in for it.
        if (!string.IsNullOrWhiteSpace(row.IconUrl) && Uri.TryCreate(row.IconUrl, UriKind.Absolute, out var uri))
        {
            var size = wide ? 110 : 84;
            var icon = new Image
            {
                Source = new BitmapImage { UriSource = uri, DecodePixelWidth = 256 },
                Width = size,
                Height = size,
                Stretch = Stretch.UniformToFill,
                IsHitTestVisible = false
            };
            Canvas.SetLeft(icon, wide ? w - size - 40 : (w - size) / 2);
            Canvas.SetTop(icon, wide ? 14 : 8);
            canvas.Children.Add(icon);
        }

        // A printed dot texture over the field: it is what stops the wash reading as a gradient
        // and makes it read as something made.
        for (var row0 = 0; row0 < h / 7; row0++)
        {
            for (var col = 0; col < w / 7; col++)
            {
                var dot = new Ellipse
                {
                    Width = 1.6,
                    Height = 1.6,
                    Fill = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255))
                };
                Canvas.SetLeft(dot, 3 + col * 7);
                Canvas.SetTop(dot, 3 + row0 * 7);
                canvas.Children.Add(dot);
            }
        }

        // The corners sink: the card is darker at its edges than at its light.
        var vignette = new Rectangle { Width = w, Height = h };
        var vFill = new RadialGradientBrush
        {
            Center = new Point(0.45, 0.35),
            GradientOrigin = new Point(0.45, 0.35),
            RadiusX = 0.75,
            RadiusY = 0.85
        };
        vFill.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0, 0, 0, 0), Offset = 0.45 });
        vFill.GradientStops.Add(new GradientStop { Color = Color.FromArgb(120, 0x08, 0x08, 0x0A), Offset = 1 });
        vignette.Fill = vFill;
        canvas.Children.Add(vignette);

        // The words sit on the lower part of the art, so the art itself has to give way there:
        // a scrim that goes solid by the band and leaves the mark above it untouched.
        var scrimFrom = wide ? 84 : 88;
        var scrim = new Rectangle { Width = w, Height = h - scrimFrom };
        var scrimFill = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        scrimFill.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0, 0x0C, 0x0C, 0x0E), Offset = 0 });
        scrimFill.GradientStops.Add(new GradientStop { Color = Color.FromArgb(150, 0x0C, 0x0C, 0x0E), Offset = 0.35 });
        scrimFill.GradientStops.Add(new GradientStop { Color = Color.FromArgb(225, 0x0C, 0x0C, 0x0E), Offset = 0.75 });
        scrimFill.GradientStops.Add(new GradientStop { Color = Color.FromArgb(235, 0x0C, 0x0C, 0x0E), Offset = 1 });
        scrim.Fill = scrimFill;
        Canvas.SetTop(scrim, scrimFrom);
        canvas.Children.Add(scrim);

        if (wide)
        {
            var side = new Rectangle { Width = w * 0.62, Height = h };
            var sideFill = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
            sideFill.GradientStops.Add(new GradientStop { Color = Color.FromArgb(215, 0x0C, 0x0C, 0x0E), Offset = 0 });
            sideFill.GradientStops.Add(new GradientStop { Color = Color.FromArgb(150, 0x0C, 0x0C, 0x0E), Offset = 0.55 });
            sideFill.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0, 0x0C, 0x0C, 0x0E), Offset = 1 });
            side.Fill = sideFill;
            canvas.Children.Add(side);
        }

        return canvas;
    }
}

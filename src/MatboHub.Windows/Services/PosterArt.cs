using System;
using System.Threading.Tasks;
using MatboHub.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;

namespace MatboHub.Services;

/// <summary>Which composition a card's poster is made of.</summary>
public enum PosterStyle
{
    /// <summary>Big overlapping rings around a glow.</summary>
    Rings,

    /// <summary>A field of small dots with one beam of light across it.</summary>
    Dots,

    /// <summary>Diagonal bands under a large soft bloom.</summary>
    Bands
}

/// <summary>
/// The picture on a card, built rather than sourced.
///
/// Every app gets its own composition out of the same small set of primitives - rings, dot
/// fields, beams, blooms, diagonal bands - drawn in that app's own icon colour, so the card reads
/// as that app's poster without any of the shapes being its icon. Everything is vector: strokes
/// and gradients scale with the display, so nothing turns to soup at 200 percent. The composition
/// is seeded from the app's id through a hash that is the same in every launch, so a card looks
/// the same today and tomorrow.
///
/// The energy stays in the upper part of the card. A scrim falls away towards the band, because
/// the band carries the words and has to stay the calmest thing on the card.
/// </summary>
public static class PosterArt
{
    private const double W = 300;
    private const double H = 225;

    // Where the composition starts to give way to the band.
    private const double CalmFrom = 138;

    public static void Fill(Border host, AppRow row, PosterStyle style)
    {
        _ = BuildAsync(host, row, style);
    }

    private static async Task BuildAsync(Border host, AppRow row, PosterStyle style)
    {
        try
        {
            // A poster with no colour of its own is still a poster: it is drawn in graphite
            // rather than skipped, so the card never goes back to being an empty plate.
            var colour = await IconColours.OfAsync(row) ?? Color.FromArgb(255, 0x66, 0x66, 0x6E);
            host.Child = Compose(row.Id, colour, style);
        }
        catch (Exception ex)
        {
            Log.Warn($"Poster: {row.Id} could not be composed ({ex.Message})");
        }
    }

    private static FrameworkElement Compose(string id, Color colour, PosterStyle style)
    {
        var canvas = new Canvas { Width = W, Height = H, IsHitTestVisible = false };

        var seed = unchecked((uint)StableHash.Of(id) * 2654435761u) | 1u;
        var light = Lift(colour, 1.55);
        var mid = colour;
        var deep = Lift(colour, 0.45);
        var accent = Rotate(colour, 38);

        switch (style)
        {
            case PosterStyle.Dots:
                Dots(canvas, ref seed, light, mid, accent);
                break;
            case PosterStyle.Bands:
                Bands(canvas, ref seed, light, mid, deep, accent);
                break;
            default:
                Rings(canvas, ref seed, light, mid, deep, accent);
                break;
        }

        // The band's half of the card: the composition fades out under it, so the words are read
        // against quiet ground and never against a shape.
        var calm = new Rectangle { Width = W, Height = H - CalmFrom };
        var fade = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1)
        };
        fade.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0, 0x23, 0x23, 0x23), Offset = 0 });
        fade.GradientStops.Add(new GradientStop { Color = Color.FromArgb(200, 0x23, 0x23, 0x23), Offset = 0.55 });
        fade.GradientStops.Add(new GradientStop { Color = Color.FromArgb(255, 0x23, 0x23, 0x23), Offset = 1 });
        calm.Fill = fade;
        Canvas.SetTop(calm, CalmFrom);
        canvas.Children.Add(calm);

        return canvas;
    }

    // ---------------------------------------------------------------- rings

    private static void Rings(Canvas canvas, ref uint seed, Color light, Color mid, Color deep, Color accent)
    {
        Glow(canvas, 150, 24, 190, mid, 130);

        Ring(canvas, 236, 232, 92, light, 2, 0.55);
        Ring(canvas, 176, 176, 74, accent, 3, 0.7);
        Ring(canvas, 118, 118, 62, mid, 5, 0.85);

        for (var i = 0; i < 7; i++)
        {
            var size = Rand(ref seed, 4, 9);
            Dot(canvas, Rand(ref seed, 24, W - 24), Rand(ref seed, 18, 118), size,
                i % 3 == 0 ? accent : light, 0.5 + Rand(ref seed, 0, 0.45));
        }
    }

    // ---------------------------------------------------------------- dots

    private static void Dots(Canvas canvas, ref uint seed, Color light, Color mid, Color accent)
    {
        // One beam across the card, drawn before the dots so the dots sit in its light.
        var beam = new Rectangle { Width = 84, Height = 420 };
        var beamFill = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 0)
        };
        beamFill.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0, light.R, light.G, light.B), Offset = 0 });
        beamFill.GradientStops.Add(new GradientStop { Color = Color.FromArgb(120, light.R, light.G, light.B), Offset = 0.5 });
        beamFill.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0, light.R, light.G, light.B), Offset = 1 });
        beam.Fill = beamFill;
        beam.RenderTransform = new RotateTransform { Angle = -22, CenterX = 42, CenterY = 210 };
        Canvas.SetLeft(beam, 178);
        Canvas.SetTop(beam, -90);
        canvas.Children.Add(beam);

        Glow(canvas, 130, 18, 180, mid, 90);

        for (var row = 0; row < 5; row++)
        {
            for (var col = 0; col < 9; col++)
            {
                var x = 22 + col * 32 + Rand(ref seed, -5, 5);
                var y = 16 + row * 26 + Rand(ref seed, -4, 4);
                var size = Rand(ref seed, 2.5, 6);
                var near = 1.0 - (Math.Abs(x - 190) + Math.Abs(y - 70)) / 320.0;
                Dot(canvas, x, y, size, col % 4 == 0 ? accent : light,
                    0.18 + Math.Max(0, near) * 0.6);
            }
        }
    }

    // ---------------------------------------------------------------- bands

    private static void Bands(Canvas canvas, ref uint seed, Color light, Color mid, Color deep, Color accent)
    {
        Glow(canvas, 110, 12, 230, light, 120);

        for (var i = 0; i < 4; i++)
        {
            var width = 26 + i * 22 + Rand(ref seed, 0, 14);
            var band = new Rectangle { Width = width, Height = 460 };
            var fill = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(1, 1)
            };
            var tone = i % 2 == 0 ? mid : accent;
            fill.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0, tone.R, tone.G, tone.B), Offset = 0 });
            fill.GradientStops.Add(new GradientStop { Color = Color.FromArgb(150, tone.R, tone.G, tone.B), Offset = 0.45 });
            fill.GradientStops.Add(new GradientStop { Color = Color.FromArgb(30, deep.R, deep.G, deep.B), Offset = 1 });
            band.Fill = fill;
            band.Opacity = 0.55 + i * 0.1;
            band.RenderTransform = new RotateTransform { Angle = -26, CenterX = width / 2, CenterY = 230 };
            Canvas.SetLeft(band, 26 + i * 58 + Rand(ref seed, -8, 8));
            Canvas.SetTop(band, -120);
            canvas.Children.Add(band);
        }

        Ring(canvas, 120, 120, 150, light, 2, 0.35);
        Ring(canvas, 78, 78, 96, accent, 3, 0.5);
    }

    // ---------------------------------------------------------------- primitives

    private static void Ring(Canvas canvas, double size, double left, double top, Color colour, double thickness, double opacity)
    {
        var ring = new Ellipse
        {
            Width = size,
            Height = size,
            Stroke = new SolidColorBrush(Color.FromArgb((byte)(255 * opacity), colour.R, colour.G, colour.B)),
            StrokeThickness = thickness,
            Fill = null
        };
        Canvas.SetLeft(ring, left);
        Canvas.SetTop(ring, top);
        canvas.Children.Add(ring);
    }

    private static void Dot(Canvas canvas, double x, double y, double size, Color colour, double opacity)
    {
        var dot = new Ellipse
        {
            Width = size,
            Height = size,
            Fill = new SolidColorBrush(Color.FromArgb((byte)(255 * Math.Clamp(opacity, 0, 1)), colour.R, colour.G, colour.B))
        };
        Canvas.SetLeft(dot, x);
        Canvas.SetTop(dot, y);
        canvas.Children.Add(dot);
    }

    private static void Glow(Canvas canvas, double left, double top, double diameter, Color colour, byte alpha)
    {
        var glow = new Ellipse { Width = diameter, Height = diameter };
        var brush = new RadialGradientBrush
        {
            Center = new Point(0.5, 0.5),
            GradientOrigin = new Point(0.5, 0.5),
            RadiusX = 0.5,
            RadiusY = 0.5
        };
        brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(alpha, colour.R, colour.G, colour.B), Offset = 0 });
        brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb((byte)(alpha / 3), colour.R, colour.G, colour.B), Offset = 0.55 });
        brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0, colour.R, colour.G, colour.B), Offset = 1 });
        glow.Fill = brush;
        Canvas.SetLeft(glow, left);
        Canvas.SetTop(glow, top);
        canvas.Children.Add(glow);
    }

    // ---------------------------------------------------------------- colour

    /// <summary>The same colour, lighter or darker, keeping its hue.</summary>
    public static Color Lift(Color colour, double factor) => Color.FromArgb(
        colour.A,
        (byte)Math.Clamp(colour.R * factor, 0, 255),
        (byte)Math.Clamp(colour.G * factor, 0, 255),
        (byte)Math.Clamp(colour.B * factor, 0, 255));

    /// <summary>The same colour turned around the wheel, for a second shape colour that belongs.</summary>
    private static Color Rotate(Color colour, double degrees)
    {
        var (h, s, v) = ToHsv(colour);
        h = (h + degrees) % 360;
        return FromHsv(h, Math.Clamp(s * 1.1, 0, 1), v);
    }

    private static (double H, double S, double V) ToHsv(Color colour)
    {
        double r = colour.R / 255.0, g = colour.G / 255.0, b = colour.B / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var delta = max - min;

        double h = 0;
        if (delta > 0)
        {
            if (max == r) h = 60 * (((g - b) / delta) % 6);
            else if (max == g) h = 60 * ((b - r) / delta + 2);
            else h = 60 * ((r - g) / delta + 4);
        }

        if (h < 0) h += 360;
        return (h, max <= 0 ? 0 : delta / max, max);
    }

    private static Color FromHsv(double h, double s, double v)
    {
        var c = v * s;
        var x = c * (1 - Math.Abs((h / 60) % 2 - 1));
        var m = v - c;

        (double r, double g, double b) = h switch
        {
            < 60 => (c, x, 0.0),
            < 120 => (x, c, 0.0),
            < 180 => (0.0, c, x),
            < 240 => (0.0, x, c),
            < 300 => (x, 0.0, c),
            _ => (c, 0.0, x)
        };

        return Color.FromArgb(255,
            (byte)Math.Clamp((r + m) * 255, 0, 255),
            (byte)Math.Clamp((g + m) * 255, 0, 255),
            (byte)Math.Clamp((b + m) * 255, 0, 255));
    }

    // ---------------------------------------------------------------- seed

    private static double Rand(ref uint seed, double min, double max)
    {
        seed = unchecked(seed * 1664525u + 1013904223u);
        var unit = (seed >> 8) / (double)(1 << 24);
        return min + unit * (max - min);
    }
}

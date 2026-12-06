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
    Bands,

    /// <summary>The dot field pushed hard: a hot light source, a denser field, a sweep of sparks.</summary>
    DotsLoud,

    /// <summary>Heavy overlapping rings round a hot core, cut by two bright slashes.</summary>
    RingsLoud,

    /// <summary>Big angular shards thrown across a hard bloom.</summary>
    Shards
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
            case PosterStyle.DotsLoud:
                DotsLoud(canvas, ref seed, light, mid, deep, accent);
                break;
            case PosterStyle.RingsLoud:
                RingsLoud(canvas, ref seed, light, mid, deep, accent);
                break;
            case PosterStyle.Shards:
                Shards(canvas, ref seed, light, mid, deep, accent);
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

    // ---------------------------------------------------------------- loud: dots

    private static void DotsLoud(Canvas canvas, ref uint seed, Color light, Color mid, Color deep, Color accent)
    {
        // Shadow first: a pool of near-black in the lower left, so the light in the upper right
        // has something to be bright against.
        Shade(canvas, -70, 40, 300, 190);
        Shade(canvas, 150, 150, 260, 120);

        // The beam, wide and bright, crossing the whole card.
        var beam = new Rectangle { Width = 120, Height = 520 };
        var beamFill = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        beamFill.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0, light.R, light.G, light.B), Offset = 0 });
        beamFill.GradientStops.Add(new GradientStop { Color = Color.FromArgb(210, light.R, light.G, light.B), Offset = 0.5 });
        beamFill.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0, light.R, light.G, light.B), Offset = 1 });
        beam.Fill = beamFill;
        beam.RenderTransform = new RotateTransform { Angle = -24, CenterX = 60, CenterY = 250 };
        Canvas.SetLeft(beam, 168);
        Canvas.SetTop(beam, -140);
        canvas.Children.Add(beam);

        // The light source: a hot core inside a wide bloom.
        Glow(canvas, 96, -22, 260, mid, 150);
        Hot(canvas, 168, 40, 96, light, 235);

        // A ring thrown out of the light, and one more further off.
        Ring(canvas, 210, 112, -8, light, 2.5, 0.6);
        Ring(canvas, 300, 66, -56, accent, 2, 0.4);

        // The field: denser than the quiet version, brighter close to the light.
        for (var row = 0; row < 7; row++)
        {
            for (var col = 0; col < 11; col++)
            {
                var x = 14 + col * 27 + Rand(ref seed, -6, 6);
                var y = 8 + row * 20 + Rand(ref seed, -4, 4);
                var size = Rand(ref seed, 2.5, 7.5);
                var near = 1.0 - (Math.Abs(x - 190) + Math.Abs(y - 62)) / 300.0;
                var glow = Math.Max(0, near);
                var tone = col % 3 == 0 ? accent : light;
                Dot(canvas, x, y, size, tone, 0.22 + glow * 0.72);
                if (size > 6.2 && glow > 0.45)
                {
                    Spark(canvas, x - 5, y - 5, size * 3.4, light, 0.85);
                }
            }
        }

        // Two sparks of the eye, away from the field, so the composition has a second beat.
        Spark(canvas, 236, 26, 34, accent, 0.9);
        Spark(canvas, 40, 96, 22, light, 0.75);

        // A thin bright slash under the light, the edge of the beam.
        Slash(canvas, 150, -30, 2, 330, light, 0.7);
    }

    // ---------------------------------------------------------------- loud: rings

    private static void RingsLoud(Canvas canvas, ref uint seed, Color light, Color mid, Color deep, Color accent)
    {
        Shade(canvas, -80, 60, 280, 185);

        Glow(canvas, 66, -44, 300, mid, 165);
        Hot(canvas, 130, 16, 120, light, 225);

        // Heavy rings, each one offset, so they read as a set thrown out of the core.
        Ring(canvas, 300, 60, -70, light, 3, 0.5);
        Ring(canvas, 240, 92, -40, accent, 8, 0.8);
        Ring(canvas, 186, 118, -14, mid, 12, 0.9);
        Ring(canvas, 130, 146, 12, light, 5, 0.85);

        // Two slashes cutting the rings, the strongest lines on the card.
        Slash(canvas, 120, -40, 3, 360, light, 0.8);
        Slash(canvas, 208, -60, 2, 300, accent, 0.7);

        Spark(canvas, 244, 18, 40, light, 0.95);
        Spark(canvas, 60, 88, 24, accent, 0.8);
        Spark(canvas, 176, 96, 16, light, 0.7);

        for (var i = 0; i < 9; i++)
        {
            var size = Rand(ref seed, 3, 7);
            Dot(canvas, Rand(ref seed, 20, W - 20), Rand(ref seed, 14, 126), size,
                i % 2 == 0 ? accent : light, 0.45 + Rand(ref seed, 0, 0.5));
        }
    }

    // ---------------------------------------------------------------- loud: shards

    private static void Shards(Canvas canvas, ref uint seed, Color light, Color mid, Color deep, Color accent)
    {
        Shade(canvas, 120, 90, 300, 150);

        Glow(canvas, 80, -50, 280, light, 150);

        // Big angular shards, hard edges, no blur: they are the loudest thing on the card.
        Shard(canvas, 78, 44, 96, -26, accent, 0.55);
        Shard(canvas, 52, 88, 74, 18, mid, 0.7);
        Shard(canvas, 104, 18, 62, -52, light, 0.5);
        Shard(canvas, 46, 60, 40, -8, light, 0.85);

        // A hard bloom behind the shards' meeting point.
        Hot(canvas, 44, 34, 110, light, 210);

        Ring(canvas, 250, 40, -56, light, 2, 0.4);
        Slash(canvas, 96, -20, 2.5, 330, light, 0.65);

        Spark(canvas, 132, 30, 38, light, 0.95);
        Spark(canvas, 206, 74, 20, accent, 0.8);

        for (var i = 0; i < 6; i++)
        {
            Dot(canvas, Rand(ref seed, 180, W - 20), Rand(ref seed, 16, 110), Rand(ref seed, 3, 6),
                light, 0.4 + Rand(ref seed, 0, 0.45));
        }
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

    /// <summary>A pool of near-black, so the light has something to be bright against.</summary>
    private static void Shade(Canvas canvas, double left, double top, double diameter, byte alpha)
    {
        var shade = new Ellipse { Width = diameter, Height = diameter };
        var brush = new RadialGradientBrush
        {
            Center = new Point(0.5, 0.5),
            GradientOrigin = new Point(0.5, 0.5),
            RadiusX = 0.5,
            RadiusY = 0.5
        };
        var dark = Color.FromArgb(255, 0x0C, 0x0C, 0x0E);
        brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(alpha, dark.R, dark.G, dark.B), Offset = 0 });
        brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb((byte)(alpha / 2), dark.R, dark.G, dark.B), Offset = 0.5 });
        brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0, dark.R, dark.G, dark.B), Offset = 1 });
        shade.Fill = brush;
        Canvas.SetLeft(shade, left);
        Canvas.SetTop(shade, top);
        canvas.Children.Add(shade);
    }

    /// <summary>A small bright source: a solid centre with a short falloff round it.</summary>
    private static void Hot(Canvas canvas, double left, double top, double diameter, Color colour, byte alpha)
    {
        var halo = new Ellipse { Width = diameter, Height = diameter };
        var brush = new RadialGradientBrush
        {
            Center = new Point(0.5, 0.5),
            GradientOrigin = new Point(0.5, 0.5),
            RadiusX = 0.5,
            RadiusY = 0.5
        };
        brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(alpha, colour.R, colour.G, colour.B), Offset = 0 });
        brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb((byte)(alpha * 0.5), colour.R, colour.G, colour.B), Offset = 0.35 });
        brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0, colour.R, colour.G, colour.B), Offset = 1 });
        halo.Fill = brush;
        Canvas.SetLeft(halo, left);
        Canvas.SetTop(halo, top);
        canvas.Children.Add(halo);

        var core = new Ellipse
        {
            Width = diameter * 0.3,
            Height = diameter * 0.3,
            Fill = new SolidColorBrush(Color.FromArgb((byte)Math.Clamp(alpha + 20, 0, 255), colour.R, colour.G, colour.B))
        };
        Canvas.SetLeft(core, left + diameter * 0.35);
        Canvas.SetTop(core, top + diameter * 0.35);
        canvas.Children.Add(core);
    }

    /// <summary>A four-point star: the thing the eye lands on first.</summary>
    private static void Spark(Canvas canvas, double left, double top, double size, Color colour, double opacity)
    {
        var star = new Polygon();
        star.Points.Add(new Point(size / 2, 0));
        star.Points.Add(new Point(size * 0.62, size * 0.38));
        star.Points.Add(new Point(size, size / 2));
        star.Points.Add(new Point(size * 0.62, size * 0.62));
        star.Points.Add(new Point(size / 2, size));
        star.Points.Add(new Point(size * 0.38, size * 0.62));
        star.Points.Add(new Point(0, size / 2));
        star.Points.Add(new Point(size * 0.38, size * 0.38));
        star.Fill = new SolidColorBrush(Color.FromArgb((byte)(255 * Math.Clamp(opacity, 0, 1)), colour.R, colour.G, colour.B));
        Canvas.SetLeft(star, left);
        Canvas.SetTop(star, top);
        canvas.Children.Add(star);
    }

    /// <summary>A thin bright line, as long as the card and turned on its own centre.</summary>
    private static void Slash(Canvas canvas, double left, double top, double thickness, double length, Color colour, double opacity)
    {
        var line = new Rectangle
        {
            Width = thickness,
            Height = length,
            Fill = new SolidColorBrush(Color.FromArgb((byte)(255 * Math.Clamp(opacity, 0, 1)), colour.R, colour.G, colour.B)),
            RenderTransform = new RotateTransform { Angle = 34, CenterX = thickness / 2, CenterY = length / 2 }
        };
        Canvas.SetLeft(line, left);
        Canvas.SetTop(line, top);
        canvas.Children.Add(line);
    }

    /// <summary>An angular wedge, thrown across the card at an angle.</summary>
    private static void Shard(Canvas canvas, double left, double top, double size, double angle, Color colour, double opacity)
    {
        var shard = new Polygon();
        shard.Points.Add(new Point(0, 0));
        shard.Points.Add(new Point(size, size * 0.34));
        shard.Points.Add(new Point(size * 0.22, size));
        shard.Fill = new SolidColorBrush(Color.FromArgb((byte)(255 * Math.Clamp(opacity, 0, 1)), colour.R, colour.G, colour.B));
        shard.RenderTransform = new RotateTransform { Angle = angle, CenterX = size * 0.5, CenterY = size * 0.5 };
        Canvas.SetLeft(shard, left);
        Canvas.SetTop(shard, top);
        canvas.Children.Add(shard);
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

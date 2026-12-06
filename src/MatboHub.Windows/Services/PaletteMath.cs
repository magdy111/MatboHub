using System;
using System.Globalization;

namespace MatboHub.Services;

/// <summary>
/// The arithmetic behind the themes: WCAG contrast, mixing, and turning one colour from a card
/// picture into a whole page. It is kept free of WinUI types so the tests can run it on any
/// machine, and so the fallback rule is one function instead of a habit spread across the pages.
/// </summary>
public static class PaletteMath
{
    public readonly record struct Rgb(byte R, byte G, byte B);

    /// <summary>Body text against its own background: 4.5 is the WCAG AA floor, 7 is AAA.</summary>
    public const double BodyTextFloor = 4.5;

    /// <summary>A control, a bar or an icon against the page: 3 is the WCAG AA floor for those.</summary>
    public const double ControlFloor = 3.0;

    public static Rgb Parse(string hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return new Rgb(0, 0, 0);
        var text = hex.Trim();
        if (text.StartsWith("#", StringComparison.Ordinal)) text = text[1..];
        if (text.Length == 8) text = text[2..];
        if (text.Length != 6) return new Rgb(0, 0, 0);
        return new Rgb(
            byte.Parse(text[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture),
            byte.Parse(text[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture),
            byte.Parse(text[4..], NumberStyles.HexNumber, CultureInfo.InvariantCulture));
    }

    public static string ToHex(Rgb c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    private static double Channel(byte value)
    {
        var v = value / 255.0;
        return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
    }

    /// <summary>Relative luminance, the WCAG definition: 0 is black, 1 is white.</summary>
    public static double Luminance(Rgb c) =>
        0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);

    /// <summary>Contrast ratio between two colours: 1 is identical, 21 is black on white.</summary>
    public static double Contrast(Rgb a, Rgb b)
    {
        var la = Luminance(a);
        var lb = Luminance(b);
        var light = Math.Max(la, lb);
        var dark = Math.Min(la, lb);
        return (light + 0.05) / (dark + 0.05);
    }

    public static Rgb Mix(Rgb a, Rgb b, double t)
    {
        t = Math.Clamp(t, 0, 1);
        return new Rgb(
            (byte)Math.Round(a.R + (b.R - a.R) * t),
            (byte)Math.Round(a.G + (b.G - a.G) * t),
            (byte)Math.Round(a.B + (b.B - a.B) * t));
    }

    public static Rgb Darken(Rgb c, double amount) => Mix(c, new Rgb(0, 0, 0), amount);
    public static Rgb Lighten(Rgb c, double amount) => Mix(c, new Rgb(255, 255, 255), amount);

    /// <summary>
    /// The page, built from one colour. Dark keeps the app's own paper: the tint is in the
    /// surfaces and the accent, never in the text. Light does the same the other way round.
    /// </summary>
    public static ThemeSpec FromSeed(Rgb seed, bool light)
    {
        if (light)
        {
            return new ThemeSpec
            {
                Id = "tint-light",
                Light = true,
                Bg = ToHex(Mix(seed, new Rgb(255, 255, 255), 0.93)),
                Card = ToHex(Mix(seed, new Rgb(255, 255, 255), 0.975)),
                Surface = ToHex(Mix(seed, new Rgb(255, 255, 255), 0.87)),
                Border = ToHex(Mix(seed, new Rgb(255, 255, 255), 0.76)),
                BorderStrong = ToHex(Mix(seed, new Rgb(255, 255, 255), 0.62)),
                Divider = ToHex(Mix(seed, new Rgb(255, 255, 255), 0.84)),
                Text = ToHex(EnsureText(Mix(seed, new Rgb(18, 16, 14), 0.9), Mix(seed, new Rgb(255, 255, 255), 0.93), true)),
                TextMuted = ToHex(EnsureText(Mix(seed, new Rgb(60, 56, 52), 0.72), Mix(seed, new Rgb(255, 255, 255), 0.93), true)),
                TextDim = ToHex(EnsureText(Mix(seed, new Rgb(90, 86, 80), 0.6), Mix(seed, new Rgb(255, 255, 255), 0.93), true)),
                Accent = ToHex(AccentAndInk(Darken(seed, 0.28), Mix(seed, new Rgb(255, 255, 255), 0.93), true).Accent),
                AccentInk = AccentAndInk(Darken(seed, 0.28), Mix(seed, new Rgb(255, 255, 255), 0.93), true).Ink,
                DangerSurface = ToHex(Mix(new Rgb(0x9E, 0x2B, 0x1E), new Rgb(255, 255, 255), 0.86)),
                DangerText = "#8E2418",
                CardEdge = ToHex(Mix(seed, new Rgb(255, 255, 255), 0.8)),
                TextSoft = ToHex(Mix(seed, new Rgb(18, 16, 14), 0.92)),
                QuietSoft = ToHex(Mix(seed, new Rgb(70, 66, 60), 0.62)),
                ButtonFace = "#1A1815",
                ButtonInk = "#FFFFFF",
            };
        }

        return new ThemeSpec
        {
            Id = "tint-dark",
            Light = false,
            Bg = ToHex(Mix(seed, new Rgb(0x20, 0x20, 0x20), 0.9)),
            Card = ToHex(Mix(seed, new Rgb(0x26, 0x26, 0x26), 0.86)),
            Surface = ToHex(Mix(seed, new Rgb(0x38, 0x38, 0x38), 0.78)),
            Border = ToHex(Mix(seed, new Rgb(0x3A, 0x3A, 0x3A), 0.72)),
            BorderStrong = ToHex(Mix(seed, new Rgb(0x46, 0x46, 0x46), 0.66)),
            Divider = ToHex(Mix(seed, new Rgb(0x31, 0x31, 0x31), 0.8)),
            Text = ToHex(EnsureText(new Rgb(0xE8, 0xE6, 0xE3), Mix(seed, new Rgb(0x20, 0x20, 0x20), 0.9), false)),
            TextMuted = ToHex(EnsureText(Mix(seed, new Rgb(0x9A, 0x9A, 0x9A), 0.82), Mix(seed, new Rgb(0x20, 0x20, 0x20), 0.9), false)),
            TextDim = ToHex(EnsureText(new Rgb(0x8A, 0x8A, 0x8A), Mix(seed, new Rgb(0x20, 0x20, 0x20), 0.9), false)),
            Accent = ToHex(AccentAndInk(Lighten(seed, 0.12), Mix(seed, new Rgb(0x20, 0x20, 0x20), 0.9), false).Accent),
            AccentInk = AccentAndInk(Lighten(seed, 0.12), Mix(seed, new Rgb(0x20, 0x20, 0x20), 0.9), false).Ink,
            DangerSurface = "#4A2A26",
            DangerText = "#FFAA9D",
            CardEdge = ToHex(Mix(seed, new Rgb(0x3C, 0x3C, 0x3C), 0.72)),
            TextSoft = "#F2F0ED",
            QuietSoft = ToHex(Mix(seed, new Rgb(0x9A, 0x9A, 0xA2), 0.8)),
            ButtonFace = "#FFFFFF",
            ButtonInk = "#1B1B1B",
        };
    }

    /// <summary>
    /// A theme is only used if it can be read. Body text has to clear the AA floor on the page
    /// and on a card, muted text has to clear it on the page, and the accent has to be visible as
    /// a control. Anything that fails goes back to the default palette for that mode rather than
    /// being shipped as a page nobody can read.
    /// </summary>
    public static bool IsReadable(ThemeSpec spec)
    {
        var bg = Parse(spec.Bg);
        var card = Parse(spec.Card);
        var text = Parse(spec.Text);
        var muted = Parse(spec.TextMuted);
        var accent = Parse(spec.Accent);
        var accentInk = Parse(spec.AccentInk);

        return Contrast(text, bg) >= BodyTextFloor
            && Contrast(text, card) >= BodyTextFloor
            && Contrast(muted, bg) >= BodyTextFloor
            && Contrast(accent, bg) >= ControlFloor
            && Contrast(accentInk, accent) >= BodyTextFloor;
    }

    /// <summary>
    /// An accent is only useful if it can be seen as a control on the page it sits on. A colour
    /// that is too faint is walked a step at a time towards the light (on a dark page) or towards
    /// the dark (on a light page) until it clears the floor, so the accent stays recognisably the
    /// colour he picked instead of being swapped for a different one.
    /// </summary>
    public static Rgb AdjustAccent(Rgb accent, Rgb bg, bool light)
    {
        var step = light ? new Rgb(0, 0, 0) : new Rgb(255, 255, 255);
        var result = accent;
        for (var i = 0; i < 20 && Contrast(result, bg) < ControlFloor; i++)
        {
            result = Mix(result, step, 0.06);
        }
        return result;
    }

    /// <summary>
    /// Text is walked the same way an accent is: a tinted grey that cannot be read on the tinted
    /// page is pushed towards the light (or the dark) until it clears the body floor.
    /// </summary>
    public static Rgb EnsureText(Rgb colour, Rgb bg, bool light)
    {
        var step = light ? new Rgb(0, 0, 0) : new Rgb(255, 255, 255);
        var result = colour;
        for (var i = 0; i < 30 && Contrast(result, bg) < BodyTextFloor; i++)
        {
            result = Mix(result, step, 0.06);
        }
        return result;
    }

    /// <summary>
    /// The accent as it will actually be painted, with the ink that goes on it. A mid-tone colour
    /// can be visible on the page and still leave its own label unreadable, so the accent is
    /// deepened until the ink on it clears the body floor.
    /// </summary>
    public static (Rgb Accent, string Ink) AccentAndInk(Rgb accent, Rgb bg, bool light)
    {
        var a = AdjustAccent(accent, bg, light);
        var white = new Rgb(255, 255, 255);
        var black = new Rgb(0, 0, 0);
        var ink = Contrast(a, white) >= Contrast(a, black) ? white : black;
        var step = ink.R == 255 ? black : white;
        for (var i = 0; i < 20 && Contrast(a, ink) < BodyTextFloor; i++) a = Mix(a, step, 0.05);
        return (a, ToHex(ink));
    }

    /// <summary>White ink or near-black ink, whichever reads on the accent.</summary>
    public static string InkFor(Rgb accent)
    {
        var white = new Rgb(255, 255, 255);
        var black = new Rgb(0, 0, 0);
        return Contrast(accent, white) >= Contrast(accent, black) ? "#FFFFFF" : "#1A1208";
    }

    /// <summary>The page from a card colour, or the default page when the colour cannot be read.</summary>
    public static ThemeSpec TintOrFallback(Rgb seed, bool light, ThemeSpec fallback)
    {
        var made = FromSeed(seed, light);
        return IsReadable(made) ? made : fallback;
    }
}

/// <summary>Every colour a page is painted with, as hex, so it can be tested without a window.</summary>
public sealed class ThemeSpec
{
    public string Id { get; set; } = "dark";
    public bool Light { get; set; }
    public string Bg { get; set; } = "#202020";
    public string Card { get; set; } = "#262626";
    public string Surface { get; set; } = "#383838";
    public string Border { get; set; } = "#3A3A3A";
    public string BorderStrong { get; set; } = "#464646";
    public string Divider { get; set; } = "#313131";
    public string Text { get; set; } = "#E8E6E3";
    public string TextMuted { get; set; } = "#9A9A9A";
    public string TextDim { get; set; } = "#8A8A8A";
    public string Accent { get; set; } = "#C8703D";
    public string AccentInk { get; set; } = "#1A1208";
    public string DangerSurface { get; set; } = "#4A2A26";
    public string DangerText { get; set; } = "#FFAA9D";
    public string CardEdge { get; set; } = "#3C3C3C";
    public string TextSoft { get; set; } = "#F2F0ED";
    public string QuietSoft { get; set; } = "#9A9AA2";
    public string ButtonFace { get; set; } = "#FFFFFF";
    public string ButtonInk { get; set; } = "#1B1B1B";

    public ThemeSpec Clone() => (ThemeSpec)MemberwiseClone();

    public static ThemeSpec Dark => new();

    public static ThemeSpec LightDefault => new()
    {
        Id = "light",
        Light = true,
        Bg = "#F7F5F2",
        Card = "#FFFFFF",
        Surface = "#EFEBE5",
        Border = "#E2DCD3",
        BorderStrong = "#CFC7BC",
        Divider = "#E8E3DB",
        Text = "#1A1815",
        TextMuted = "#5E5850",
        TextDim = "#8A8378",
        Accent = "#B4531F",
        AccentInk = "#FFFFFF",
        DangerSurface = "#FBE9E6",
        DangerText = "#9E2B1E",
        CardEdge = "#E4DFD6",
        TextSoft = "#26231F",
        QuietSoft = "#6A645C",
        ButtonFace = "#1A1815",
        ButtonInk = "#FFFFFF",
    };
}

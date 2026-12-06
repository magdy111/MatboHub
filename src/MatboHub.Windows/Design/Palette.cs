using System;
using MatboHub.Services;
using Windows.UI;
using Microsoft.UI.Xaml.Media;

namespace Matbo.Design;

/// <summary>
/// The colours the chrome is painted with, live. One palette is in force at a time: the window
/// sets it before it builds a page, every page reads it while it builds, and a page is rebuilt
/// when the palette changes so nothing is left wearing the old one.
///
/// This replaces the fixed tokens for everything except the art drawn inside a card, which keeps
/// its own colours because a picture is not chrome.
/// </summary>
public static class Palette
{
    private static ThemeSpec _spec = ThemeSpec.Dark;

    public static ThemeSpec Spec => _spec;
    public static string Id => _spec.Id;
    public static bool IsLight => _spec.Light;

    public static void Use(ThemeSpec spec) => _spec = spec ?? ThemeSpec.Dark;

    public static Color Bg => Of(_spec.Bg);
    public static Color Card => Of(_spec.Card);
    public static Color Surface => Of(_spec.Surface);
    public static Color Border => Of(_spec.Border);
    public static Color BorderStrong => Of(_spec.BorderStrong);
    public static Color Divider => Of(_spec.Divider);
    public static Color Text => Of(_spec.Text);
    public static Color TextMuted => Of(_spec.TextMuted);
    public static Color TextDim => Of(_spec.TextDim);
    public static Color Accent => Of(_spec.Accent);
    public static Color AccentInk => Of(_spec.AccentInk);
    public static Color DangerSurface => Of(_spec.DangerSurface);
    public static Color DangerText => Of(_spec.DangerText);
    public static Color CardEdge => Of(_spec.CardEdge);
    public static Color TextSoft => Of(_spec.TextSoft);
    public static Color QuietSoft => Of(_spec.QuietSoft);
    public static Color ButtonFace => Of(_spec.ButtonFace);
    public static Color ButtonInk => Of(_spec.ButtonInk);

    public static Color Of(string hex)
    {
        var c = PaletteMath.Parse(hex);
        return Color.FromArgb(255, c.R, c.G, c.B);
    }

    public static SolidColorBrush Brush(Color colour) => new(colour);

    /// <summary>The hover and press shades of a surface, kept a step away from the surface itself.</summary>
    public static Color Hover => Of(PaletteMath.ToHex(PaletteMath.IsLight
        ? PaletteMath.Mix(PaletteMath.Parse(_spec.Surface), new PaletteMath.Rgb(0, 0, 0), 0.06)
        : PaletteMath.Mix(PaletteMath.Parse(_spec.Surface), new PaletteMath.Rgb(255, 255, 255), 0.05)));

    public static Color Pressed => Of(PaletteMath.ToHex(PaletteMath.IsLight
        ? PaletteMath.Mix(PaletteMath.Parse(_spec.Surface), new PaletteMath.Rgb(0, 0, 0), 0.12)
        : PaletteMath.Mix(PaletteMath.Parse(_spec.Surface), new PaletteMath.Rgb(255, 255, 255), 0.1)));
}

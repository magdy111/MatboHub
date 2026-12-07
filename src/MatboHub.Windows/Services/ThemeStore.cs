using System;
using Matbo.Design;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace MatboHub.Services;

/// <summary>
/// Which page he is on, kept in settings so the Hub opens the same way it was left. A tint is
/// stored as the colour it was made from, not as the picture it came from, so the window is the
/// same colour on a launch with no network as it was when he chose it.
/// </summary>
public static class ThemeStore
{
    public const string Dark = "dark";
    public const string Light = "light";

    /// <summary>
    /// The shared UI's six palettes, by the name the page sends. The frame, the title bar and
    /// anything the XAML side still draws are painted with these, so a palette picked on the
    /// Themes page is the same colour everywhere in the window instead of falling back to dark.
    /// </summary>
    private static readonly Dictionary<string, (string Bg, string Card, string Accent, bool Light)> Palettes = new()
    {
        ["matbo"] = ("#202020", "#262626", "#C8703D", false),
        ["midnight"] = ("#101827", "#18223A", "#5B8CFF", false),
        ["graphite"] = ("#232326", "#2C2C31", "#A9B0BC", false),
        ["amber"] = ("#211A12", "#2C2317", "#E0A33E", false),
        ["ink"] = ("#0D1416", "#142023", "#38B2A3", false),
        ["paper"] = ("#F4F1EC", "#FFFFFF", "#B4622F", true)
    };

    public static ThemeSpec Resolve(HubSettings settings)
    {
        var id = settings.Theme ?? "";
        if (string.IsNullOrWhiteSpace(id) || id == Dark) return WithAccent(ThemeSpec.Dark, settings);
        if (id == Light) return WithAccent(ThemeSpec.LightDefault, settings);

        if (id.StartsWith("tint:", StringComparison.Ordinal))
        {
            var light = id.EndsWith(":light", StringComparison.Ordinal);
            var seed = PaletteMath.Parse(settings.ThemeSeed);
            var fallback = light ? ThemeSpec.LightDefault : ThemeSpec.Dark;
            return WithAccent(PaletteMath.TintOrFallback(seed, light, fallback), settings);
        }

        if (Palettes.TryGetValue(id, out var palette))
        {
            var spec = palette.Light ? ThemeSpec.LightDefault.Clone() : ThemeSpec.Dark.Clone();
            spec.Id = id;
            spec.Light = palette.Light;
            spec.Bg = palette.Bg;
            spec.Card = palette.Card;
            var own = PaletteMath.AccentAndInk(PaletteMath.Parse(palette.Accent), PaletteMath.Parse(palette.Bg), palette.Light);
            spec.Accent = PaletteMath.ToHex(own.Accent);
            spec.AccentInk = own.Ink;
            return WithAccent(spec, settings);
        }

        return WithAccent(ThemeSpec.Dark, settings);
    }

    /// <summary>
    /// The accent he picked, when he has one and it is switched on. Off, or nothing chosen,
    /// leaves the palette's own accent, which is what the page shows in the same state.
    /// </summary>
    private static ThemeSpec WithAccent(ThemeSpec spec, HubSettings settings)
    {
        if (!settings.AccentOn) return spec;

        var hex = settings.Accent ?? "";
        if (string.IsNullOrWhiteSpace(hex)) return spec;

        var chosen = PaletteMath.AccentAndInk(PaletteMath.Parse(hex), PaletteMath.Parse(spec.Bg), spec.Light);
        var copy = spec.Clone();
        copy.Accent = PaletteMath.ToHex(chosen.Accent);
        copy.AccentInk = chosen.Ink;
        return copy;
    }

    public static void Apply(HubSettings settings) => Palette.Use(Resolve(settings));

    /// <summary>Choose the page, remember it, and hand back what was chosen.</summary>
    public static ThemeSpec Choose(HubSettings settings, string id, string seed, string appId)
    {
        settings.Theme = id;
        settings.ThemeSeed = seed ?? "";
        settings.ThemeApp = appId ?? "";
        var spec = Resolve(settings);
        Palette.Use(spec);
        SettingsStore.Save(settings);
        return spec;
    }


    /// <summary>
    /// The colours the XAML side reads. The pages that are built in C# take the palette directly;
    /// the ones built from XAML read these resources, so they have to be in place before a page is
    /// created - which is why a page is rebuilt when the choice changes.
    /// </summary>
    public static void Publish(ThemeSpec spec)
    {
        try
        {
            var res = Application.Current?.Resources;
            if (res is null) return;

            res["ColorBg"] = Palette.Of(spec.Bg);
            res["ColorCard"] = Palette.Of(spec.Card);
            res["ColorSurface"] = Palette.Of(spec.Surface);
            res["ColorBorder"] = Palette.Of(spec.Border);
            res["ColorBorderStrong"] = Palette.Of(spec.BorderStrong);
            res["ColorDivider"] = Palette.Of(spec.Divider);
            res["ColorText"] = Palette.Of(spec.Text);
            res["ColorTextMuted"] = Palette.Of(spec.TextMuted);
            res["ColorTextDim"] = Palette.Of(spec.TextDim);
            res["ColorAccent"] = Palette.Of(spec.Accent);
            res["ColorAccentInk"] = Palette.Of(spec.AccentInk);
            res["ColorDangerSurface"] = Palette.Of(spec.DangerSurface);
            res["ColorDangerText"] = Palette.Of(spec.DangerText);
            res["ProgressTrackBrush"] = new SolidColorBrush(Palette.Of(spec.Border));

            // The one primary treatment, repainted: light pages get dark ink on a dark button,
            // dark pages keep the white one they have always had.
            if (res.TryGetValue("DefaultButtonStyle", out var baseValue) && baseValue is Style based)
            {
                var style = new Style(typeof(Button)) { BasedOn = based };
                style.Setters.Add(new Setter(Control.BackgroundProperty, new SolidColorBrush(Palette.Of(spec.ButtonFace))));
                style.Setters.Add(new Setter(Control.ForegroundProperty, new SolidColorBrush(Palette.Of(spec.ButtonInk))));
                style.Setters.Add(new Setter(Control.BorderBrushProperty, new SolidColorBrush(Palette.Of(spec.ButtonFace))));
                res["PrimaryButtonStyle"] = style;
            }
        }
        catch (Exception ex)
        {
            Log.Warn("Theme: the page could not be published (" + ex.Message + ")");
        }
    }

    /// <summary>The settings id for a page built from a card colour.</summary>
    public static string TintId(string appId, bool light) => $"tint:{appId}:{(light ? "light" : "dark")}";
}

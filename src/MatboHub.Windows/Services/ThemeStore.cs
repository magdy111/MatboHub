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

    public static ThemeSpec Resolve(HubSettings settings)
    {
        var id = settings.Theme ?? "";
        if (string.IsNullOrWhiteSpace(id) || id == Dark) return ThemeSpec.Dark;
        if (id == Light) return ThemeSpec.LightDefault;

        if (id.StartsWith("tint:", StringComparison.Ordinal))
        {
            var light = id.EndsWith(":light", StringComparison.Ordinal);
            var seed = PaletteMath.Parse(settings.ThemeSeed);
            var fallback = light ? ThemeSpec.LightDefault : ThemeSpec.Dark;
            return PaletteMath.TintOrFallback(seed, light, fallback);
        }

        return ThemeSpec.Dark;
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

            // The stock controls - a filter chip, a switch, a focus ring - take their colour from
            // the system accent, which is Windows' blue. The page's own accent replaces it, so a
            // chip is not the one blue thing on a page that is not blue.
            var accent = Palette.Of(spec.Accent);
            res["SystemAccentColor"] = accent;
            res["SystemAccentColorLight1"] = Palette.Of(PaletteMath.ToHex(PaletteMath.Lighten(PaletteMath.Parse(spec.Accent), 0.12)));
            res["SystemAccentColorLight2"] = Palette.Of(PaletteMath.ToHex(PaletteMath.Lighten(PaletteMath.Parse(spec.Accent), 0.24)));
            res["SystemAccentColorLight3"] = Palette.Of(PaletteMath.ToHex(PaletteMath.Lighten(PaletteMath.Parse(spec.Accent), 0.36)));
            res["SystemAccentColorDark1"] = Palette.Of(PaletteMath.ToHex(PaletteMath.Darken(PaletteMath.Parse(spec.Accent), 0.12)));
            res["SystemAccentColorDark2"] = Palette.Of(PaletteMath.ToHex(PaletteMath.Darken(PaletteMath.Parse(spec.Accent), 0.24)));
            res["SystemAccentColorDark3"] = Palette.Of(PaletteMath.ToHex(PaletteMath.Darken(PaletteMath.Parse(spec.Accent), 0.36)));
            res["AccentFillColorDefaultBrush"] = new SolidColorBrush(accent);
            res["AccentTextFillColorPrimaryBrush"] = new SolidColorBrush(accent);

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

using MatboHub.Services;

namespace HubLogic;

// The themes: a page is only used if it can be read, and a colour that cannot be read falls back
// to the default page instead of being shipped as something he cannot use.
public static class PaletteTests
{
    private static readonly string[] Accents =
    {
        "#C8703D", "#45A1BB", "#9B3EB7", "#216A84", "#3E8E5A", "#B4553F", "#C7A24A"
    };

    private static readonly string[] Seeds =
    {
        "#cf7330", "#9b3eb7", "#45a1bb", "#216a84", "#3E8E5A", "#C7A24A", "#8E4A26"
    };

    public static void All()
    {
        T.Run("contrast: black on white is 21, white on white is 1", () =>
        {
            var black = PaletteMath.Parse("#000000");
            var white = PaletteMath.Parse("#FFFFFF");
            T.True(Math.Abs(PaletteMath.Contrast(black, white) - 21) < 0.01, "black on white is 21");
            T.True(Math.Abs(PaletteMath.Contrast(white, white) - 1) < 0.001, "white on white is 1");
        });

        T.Run("contrast is the same whichever way round the pair is given", () =>
        {
            var a = PaletteMath.Parse("#C8703D");
            var b = PaletteMath.Parse("#202020");
            T.True(Math.Abs(PaletteMath.Contrast(a, b) - PaletteMath.Contrast(b, a)) < 0.0001, "symmetric");
        });

        T.Run("both default pages can be read", () =>
        {
            T.True(PaletteMath.IsReadable(ThemeSpec.Dark), "dark page readable");
            T.True(PaletteMath.IsReadable(ThemeSpec.LightDefault), "light page readable");
        });

        T.Run("every accent is visible on both default pages", () =>
        {
            foreach (var hex in Accents)
            {
                foreach (var spec in new[] { ThemeSpec.Dark, ThemeSpec.LightDefault })
                {
                    var page = spec.Clone();
                    var accent = PaletteMath.AccentAndInk(
                        PaletteMath.Parse(hex), PaletteMath.Parse(spec.Bg), spec.Light);
                    page.Accent = PaletteMath.ToHex(accent.Accent);
                    page.AccentInk = accent.Ink;
                    T.True(PaletteMath.IsReadable(page), hex + " on " + spec.Id);
                }
            }
        });

        T.Run("a page tinted from a card colour keeps its text readable", () =>
        {
            foreach (var hex in Seeds)
            {
                foreach (var light in new[] { false, true })
                {
                    var made = PaletteMath.FromSeed(PaletteMath.Parse(hex), light);
                    T.True(PaletteMath.IsReadable(made), hex + (light ? " light" : " dark"));
                }
            }
        });

        T.Run("a tint is not the default page in disguise", () =>
        {
            var tinted = PaletteMath.FromSeed(PaletteMath.Parse("#45a1bb"), false);
            T.True(tinted.Bg != ThemeSpec.Dark.Bg, "dark tint changes the page");
            var light = PaletteMath.FromSeed(PaletteMath.Parse("#45a1bb"), true);
            T.True(light.Bg != ThemeSpec.LightDefault.Bg, "light tint changes the page");
        });

        T.Run("a colour too faint to read falls back to the default page", () =>
        {
            // A near-white card on a light page: the derived page cannot carry white text, so the
            // whole page goes back to the default rather than being used as it came out.
            var faint = PaletteMath.Parse("#FDFDFD");
            var made = PaletteMath.FromSeed(faint, true);
            var chosen = PaletteMath.TintOrFallback(faint, true, ThemeSpec.LightDefault);
            T.True(!PaletteMath.IsReadable(made) || chosen.Id == made.Id, "an unreadable tint is never chosen");
            T.True(PaletteMath.IsReadable(chosen), "whatever is chosen can be read");
        });

        T.Run("a hex colour survives being written down and read back", () =>
        {
            var c = PaletteMath.Parse("#45A1BB");
            T.Eq("#45A1BB", PaletteMath.ToHex(c), "round trip");
            T.Eq((byte)0x45, c.R, "red");
            T.Eq((byte)0xA1, c.G, "green");
            T.Eq((byte)0xBB, c.B, "blue");
            T.Eq("#45A1BB", PaletteMath.ToHex(PaletteMath.Parse("45A1BB")), "no hash");
        });
    }
}

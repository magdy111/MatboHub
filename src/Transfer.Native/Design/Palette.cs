using Windows.UI;
using Microsoft.UI.Xaml.Media;

namespace Transfer.Design;

/// <summary>Dark and light, the same two sets the mockups were drawn with.</summary>
public static class Palette
{
    public static bool Light { get; private set; }

    public static void Use(bool light) => Light = light;

    static Color C(byte r, byte g, byte b) => Color.FromArgb(255, r, g, b);

    public static Color Bg => Light ? C(0xF7, 0xF5, 0xF2) : C(0x20, 0x20, 0x20);
    public static Color Card => Light ? C(0xFF, 0xFF, 0xFF) : C(0x26, 0x26, 0x26);
    public static Color Surface => Light ? C(0xEF, 0xEB, 0xE5) : C(0x38, 0x38, 0x38);
    public static Color Border => Light ? C(0xE2, 0xDC, 0xD3) : C(0x3A, 0x3A, 0x3A);
    public static Color Divider => Light ? C(0xE8, 0xE3, 0xDB) : C(0x31, 0x31, 0x31);
    public static Color Text => Light ? C(0x1A, 0x18, 0x15) : C(0xE8, 0xE6, 0xE3);
    public static Color Muted => Light ? C(0x5E, 0x58, 0x50) : C(0x9A, 0x9A, 0x9A);
    public static Color Dim => Light ? C(0x8A, 0x83, 0x78) : C(0x8A, 0x8A, 0x8A);
    public static Color Accent => Light ? C(0xB4, 0x53, 0x1F) : C(0xC8, 0x70, 0x3D);
    public static Color AccentInk => Light ? C(0xFF, 0xFF, 0xFF) : C(0x1A, 0x12, 0x08);

    public static SolidColorBrush B(Color c) => new(c);
}

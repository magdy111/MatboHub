using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI.Text;

namespace MatboHub.Services;

/// <summary>
/// A type sample, and only a sample: it puts a bundled family on the rendered tree so a page can
/// be photographed in another font without the app choosing that font anywhere. It is used by
/// the capture pass and by nothing else, it changes no setting and it ships in no page.
///
/// The three weights are separate files, because a single file cannot carry them: the family is
/// picked per element from the weight that element already asked for, so a heading is the real
/// SemiBold cut rather than a thickened Regular.
/// </summary>
internal sealed class SampleFont
{
    private const string Family = "IBM Plex Sans Arabic";

    private readonly FontFamily _regular;
    private readonly FontFamily _semiBold;
    private readonly FontFamily _bold;

    private SampleFont(FontFamily regular, FontFamily semiBold, FontFamily bold)
    {
        _regular = regular;
        _semiBold = semiBold;
        _bold = bold;
    }

    /// <summary>The sample family when this build carries it, otherwise null: a build without the
    /// files renders the current look, which is the other side of the comparison.</summary>
    public static SampleFont? Load()
    {
        try
        {
            var folder = Path.Combine(AppContext.BaseDirectory, "Assets", "Fonts");
            var regular = FamilyFile(folder, "IBMPlexSansArabic-Regular.ttf");
            var semiBold = FamilyFile(folder, "IBMPlexSansArabic-SemiBold.ttf");
            var bold = FamilyFile(folder, "IBMPlexSansArabic-Bold.ttf");
            if (regular is null) return null;

            return new SampleFont(
                new FontFamily(regular),
                new FontFamily(semiBold ?? regular),
                new FontFamily(bold ?? semiBold ?? regular));
        }
        catch (Exception ex)
        {
            Log.Warn($"Type sample: the family could not be loaded ({ex.Message})");
            return null;
        }
    }

    private static string? FamilyFile(string folder, string name)
    {
        var path = Path.Combine(folder, name);
        return File.Exists(path) ? $"ms-appx:///Assets/Fonts/{name}#{Family}" : null;
    }

    /// <summary>Puts the family on every piece of text under this root, weight for weight.</summary>
    public void Apply(DependencyObject root)
    {
        var queue = new Queue<DependencyObject>();
        queue.Enqueue(root);

        while (queue.Count > 0)
        {
            var node = queue.Dequeue();

            switch (node)
            {
                case TextBlock text:
                    text.FontFamily = Pick(text.FontWeight);
                    break;
                case Control control:
                    control.FontFamily = Pick(control.FontWeight);
                    break;
            }

            var children = VisualTreeHelper.GetChildrenCount(node);
            for (var i = 0; i < children; i++) queue.Enqueue(VisualTreeHelper.GetChild(node, i));
        }
    }

    private FontFamily Pick(FontWeight weight) =>
        weight.Weight >= 700 ? _bold : weight.Weight >= 500 ? _semiBold : _regular;
}

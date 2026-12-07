using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace MatboHub.Services;

/// <summary>
/// The Arabic interface's own typeface: IBM Plex Sans Arabic, bundled with the Hub under the
/// SIL Open Font Licence, with its licence text beside it in Assets\Fonts.
///
/// Only text that would otherwise wear the system UI font is changed, weight for weight, so a
/// heading is the real SemiBold cut rather than a thickened Regular. Icons are glyphs from an
/// icon font and keep their own family, and English text is left exactly as it was: the family
/// is put on the tree only while the interface is Arabic.
///
/// Three files, because one file cannot carry the weights. A build without them renders the
/// system font as before rather than failing.
/// </summary>
public static class ArabicType
{
    private const string Family = "IBM Plex Sans Arabic";

    private static FontFamily? _regular;
    private static FontFamily? _semiBold;
    private static FontFamily? _bold;
    private static bool _loaded;

    /// <summary>Text this class has changed, so the English side can be put back exactly.</summary>
    private static readonly ConditionalWeakTable<DependencyObject, object> Touched = new();

    /// <summary>
    /// Puts the Arabic family on every piece of text under this root, or takes it off again when
    /// the interface is English. Called wherever the page text is applied, so a page load and a
    /// language switch both end up right.
    /// </summary>
    public static void Apply(DependencyObject root)
    {
        try
        {
            if (!Localization.IsArabic)
            {
                Restore(root);
                return;
            }

            if (!Load()) return;

            foreach (var node in Nodes(root))
            {
                switch (node)
                {
                    case TextBlock text when IsSystemText(text.FontFamily):
                        text.FontFamily = Pick(text.FontWeight);
                        Touched.Remove(text);
                        Touched.Add(text, string.Empty);
                        break;

                    case Control control when IsSystemText(control.FontFamily):
                        control.FontFamily = Pick(control.FontWeight);
                        Touched.Remove(control);
                        Touched.Add(control, string.Empty);
                        break;
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Arabic type: the family could not be applied ({ex.Message})");
        }
    }

    /// <summary>Takes the family off again, leaving every element with the font it had before.</summary>
    private static void Restore(DependencyObject root)
    {
        foreach (var node in Nodes(root))
        {
            if (!Touched.TryGetValue(node, out _)) continue;

            switch (node)
            {
                case TextBlock text:
                    text.ClearValue(TextBlock.FontFamilyProperty);
                    break;
                case Control control:
                    control.ClearValue(Control.FontFamilyProperty);
                    break;
            }

            Touched.Remove(node);
        }
    }

    private static IEnumerable<DependencyObject> Nodes(DependencyObject root)
    {
        var queue = new Queue<DependencyObject>();
        queue.Enqueue(root);

        while (queue.Count > 0)
        {
            var node = queue.Dequeue();
            yield return node;

            var children = VisualTreeHelper.GetChildrenCount(node);
            for (var i = 0; i < children; i++) queue.Enqueue(VisualTreeHelper.GetChild(node, i));
        }
    }

    /// <summary>True for the font a control wears when nothing chose one: the system UI family.</summary>
    private static bool IsSystemText(FontFamily? family)
    {
        var source = family?.Source ?? "";
        return source.Length == 0 || source.StartsWith("Segoe UI", StringComparison.OrdinalIgnoreCase);
    }

    private static FontFamily Pick(Windows.UI.Text.FontWeight weight) =>
        weight.Weight >= 700 ? _bold ?? _regular! : weight.Weight >= 500 ? _semiBold ?? _regular! : _regular!;

    private static bool Load()
    {
        if (_loaded) return _regular is not null;
        _loaded = true;

        try
        {
            var folder = Path.Combine(AppContext.BaseDirectory, "Assets", "Fonts");
            var regular = FamilyFile(folder, "IBMPlexSansArabic-Regular.ttf");
            if (regular is null)
            {
                Log.Warn("Arabic type: the family is not in this build, so the system font stays");
                return false;
            }

            var semiBold = FamilyFile(folder, "IBMPlexSansArabic-SemiBold.ttf");
            var bold = FamilyFile(folder, "IBMPlexSansArabic-Bold.ttf");

            _regular = new FontFamily(regular);
            _semiBold = semiBold is null ? null : new FontFamily(semiBold);
            _bold = bold is null ? null : new FontFamily(bold);
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn($"Arabic type: the family could not be read ({ex.Message})");
            return false;
        }
    }

    private static string? FamilyFile(string folder, string name)
    {
        var path = Path.Combine(folder, name);
        return File.Exists(path) ? $"ms-appx:///Assets/Fonts/{name}#{Family}" : null;
    }
}

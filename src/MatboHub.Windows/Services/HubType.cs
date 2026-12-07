using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace MatboHub.Services;

/// <summary>
/// The interface's own typefaces, bundled with the Hub under the SIL Open Font Licence, each with
/// its licence text beside it in Assets\Fonts: IBM Plex Sans Arabic for the Arabic interface and
/// Quicksand for English.
///
/// Only text that would otherwise wear the system UI font is changed, weight for weight, so a
/// heading is the real SemiBold cut rather than a thickened Regular. Icons are glyphs from an icon
/// font and keep their own family, and a code sample keeps its monospaced one. The family follows
/// the language switch, so changing language re-dresses the same page rather than reopening it.
///
/// A weight is a file of its own, because one file cannot carry them: each file is a single
/// instance of the family, so the family is picked per element from the weight that element
/// already asked for. A build without the files renders the system font as before rather than
/// failing, which is also what the English side did before Quicksand was chosen.
/// </summary>
public static class HubType
{
    private const string Arabic = "IBM Plex Sans Arabic";
    private const string English = "Quicksand";

    /// <summary>The four cuts of one family, any of which may be missing in a build.</summary>
    private sealed class Faces
    {
        public Faces(FontFamily regular, FontFamily? medium, FontFamily? semiBold, FontFamily? bold)
        {
            Regular = regular;
            Medium = medium;
            SemiBold = semiBold;
            Bold = bold;
        }

        public FontFamily Regular { get; }
        public FontFamily? Medium { get; }
        public FontFamily? SemiBold { get; }
        public FontFamily? Bold { get; }

        public FontFamily Pick(Windows.UI.Text.FontWeight weight)
        {
            if (weight.Weight >= 700) return Bold ?? SemiBold ?? Medium ?? Regular;
            if (weight.Weight >= 600) return SemiBold ?? Medium ?? Regular;
            if (weight.Weight >= 500) return Medium ?? SemiBold ?? Regular;
            return Regular;
        }
    }

    private static Faces? _arabic;
    private static Faces? _english;
    private static bool _triedArabic;
    private static bool _triedEnglish;

    /// <summary>Text this class has changed, so another language can put its own family on it.</summary>
    private static readonly ConditionalWeakTable<DependencyObject, object> Touched = new();

    /// <summary>
    /// Puts the current language's family on every piece of text under this root. Called wherever
    /// the page text is applied, so a page load and a language switch both end up right.
    /// </summary>
    public static void Apply(DependencyObject root)
    {
        try
        {
            var faces = Localization.IsArabic ? ArabicFaces() : EnglishFaces();

            foreach (var node in Nodes(root))
            {
                TextBlock? text = null;
                Control? control = null;

                if (node is TextBlock block) text = block;
                else if (node is Control other) control = other;
                else continue;

                var ours = Touched.TryGetValue(node, out _);

                if (faces is null)
                {
                    // No bundled family for this language: whatever this class set is taken back
                    // off, leaving the element with the font it had before.
                    if (!ours) continue;
                    if (text is not null) text.ClearValue(TextBlock.FontFamilyProperty);
                    else control!.ClearValue(Control.FontFamilyProperty);
                    Touched.Remove(node);
                    continue;
                }

                var family = text is not null ? text.FontFamily : control!.FontFamily;

                // A family this class set is replaced when the language changes; a family a page
                // chose for itself, and the icon fonts, are left exactly as they are.
                if (!ours && !IsSystemText(family)) continue;

                var pick = faces.Pick(text is not null ? text.FontWeight : control!.FontWeight);
                if (text is not null) text.FontFamily = pick;
                else control!.FontFamily = pick;

                Touched.Remove(node);
                Touched.Add(node, string.Empty);
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Hub type: the family could not be applied ({ex.Message})");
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

    private static Faces? ArabicFaces()
    {
        if (!_triedArabic)
        {
            _triedArabic = true;
            _arabic = Load(Arabic, "IBMPlexSansArabic-Regular.ttf", null, "IBMPlexSansArabic-SemiBold.ttf", "IBMPlexSansArabic-Bold.ttf");
        }

        return _arabic;
    }

    private static Faces? EnglishFaces()
    {
        if (!_triedEnglish)
        {
            _triedEnglish = true;
            _english = Load(English, "Quicksand-Regular.ttf", "Quicksand-Medium.ttf", "Quicksand-SemiBold.ttf", "Quicksand-Bold.ttf");
        }

        return _english;
    }

    /// <summary>Reads the cuts this build carries. The Regular decides whether the family exists.</summary>
    private static Faces? Load(string family, string regular, string? medium, string semiBold, string bold)
    {
        try
        {
            var folder = Path.Combine(AppContext.BaseDirectory, "Assets", "Fonts");
            var regularFace = FamilyFile(folder, family, regular);
            if (regularFace is null)
            {
                Log.Warn($"Hub type: {family} is not in this build, so the system font stays");
                return null;
            }

            return new Faces(
                regularFace,
                FamilyFile(folder, family, medium),
                FamilyFile(folder, family, semiBold),
                FamilyFile(folder, family, bold));
        }
        catch (Exception ex)
        {
            Log.Warn($"Hub type: {family} could not be read ({ex.Message})");
            return null;
        }
    }

    private static FontFamily? FamilyFile(string folder, string family, string? name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        var path = Path.Combine(folder, name);
        return File.Exists(path) ? new FontFamily($"ms-appx:///Assets/Fonts/{name}#{family}") : null;
    }
}

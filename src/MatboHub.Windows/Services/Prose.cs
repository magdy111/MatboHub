using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MatboHub.Services;

/// <summary>
/// Text that arrives in two languages at once. The catalog carries English and Arabic for the
/// same changelog, and an app's notes are sometimes both under one heading, so each paragraph is
/// given the direction its own letters ask for instead of the whole block following the interface.
/// </summary>
public static class Prose
{
    /// <summary>True when most of the letters in the text are Arabic ones.</summary>
    public static bool IsMostlyArabic(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;

        var arabic = 0;
        var latin = 0;
        foreach (var ch in text)
        {
            if (ch >= '\u0600' && ch <= '\u06FF') arabic++;
            else if ((ch >= 'a' && ch <= 'z') || (ch >= 'A' && ch <= 'Z')) latin++;
        }

        return arabic > latin;
    }

    public static FlowDirection DirectionOf(string? text) =>
        IsMostlyArabic(text) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

    /// <summary>
    /// Splits the text into paragraphs and adds one block per paragraph, each in its own
    /// direction, so an English section and an Arabic one read correctly in the same column.
    /// </summary>
    public static void Fill(StackPanel host, string? text)
    {
        host.Children.Clear();
        if (string.IsNullOrWhiteSpace(text)) return;

        foreach (var raw in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var body = raw.Trim();
            if (body.Length == 0) continue;

            var arabic = IsMostlyArabic(body);
            host.Children.Add(new TextBlock
            {
                Text = body,
                TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = true,
                FlowDirection = arabic ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
                TextAlignment = arabic ? TextAlignment.Right : TextAlignment.Left,
                Style = (Style)Application.Current.Resources["BodyTextBlockStyle"]
            });
        }
    }
}

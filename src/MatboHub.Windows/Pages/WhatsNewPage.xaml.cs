using System;
using System.Collections.Generic;
using System.Linq;
using MatboHub.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MatboHub.Pages;

/// <summary>
/// What changed, inside the Hub. Each app's latest version and the notes the catalog already
/// carries, in the language the Hub is showing. Nothing here opens a browser and nothing is
/// downloaded: the update itself is still the Updates page's job.
/// </summary>
public sealed partial class WhatsNewPage : Page
{
    public WhatsNewPage()
    {
        InitializeComponent();

        // The whole page follows the language, not only its words.
        FlowDirection = Localization.Direction;
        Loaded += OnLoaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Localization.Apply(this);

        // Opening this page before anything was checked would show an empty list for a reason
        // that has nothing to do with the notes, so one check runs first.
        if (App.Updates.Rows.Count == 0)
        {
            try
            {
                await App.Updates.CheckAsync(force: false);
            }
            catch (Exception ex)
            {
                Log.Warn($"What's new: the versions could not be read ({ex.GetType().Name}: {ex.Message})");
            }
        }

        Build();
    }

    /// <summary>One block per app that carries notes, with the version above them.</summary>
    private void Build()
    {
        Host.Children.Clear();

        var rows = App.Updates.Rows
            .Where(r => !string.IsNullOrWhiteSpace(r.Notes) || !string.IsNullOrWhiteSpace(r.NotesAr))
            .OrderBy(r => r.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (rows.Count == 0)
        {
            Host.Children.Add(Body(Localization.T("whatsnew.empty")));
            return;
        }

        var shown = 0;
        foreach (var row in rows)
        {
            var notes = Tidy(Localization.Pick(row.Notes, row.NotesAr), row.AvailableVersion);
            if (notes.Length == 0) continue;

            var head = row.Title;
            if (!string.IsNullOrWhiteSpace(row.AvailableVersion)) head += " · " + row.AvailableVersion;

            var block = new StackPanel { Spacing = 8 };
            block.Children.Add(new TextBlock
            {
                Text = head,
                Style = Style("TextTitleStyle"),
                TextWrapping = TextWrapping.Wrap,
                MaxLines = 2,
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            var prose = new StackPanel { Spacing = 4 };
            Prose.Fill(prose, notes);
            block.Children.Add(prose);

            Host.Children.Add(block);
            shown++;
        }

        if (shown == 0) Host.Children.Add(Body(Localization.T("whatsnew.empty")));
    }

    /// <summary>
    /// The notes as a person reads them, not as the release body stores them. The body carries
    /// markdown markers, rule lines, and then the app's install instructions after a rule; none
    /// of that is what changed, so it is taken out here rather than shown raw.
    /// </summary>
    private static string Tidy(string? notes, string version)
    {
        if (string.IsNullOrWhiteSpace(notes)) return "";

        var kept = new List<string>();
        foreach (var raw in notes.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var line = raw.Trim();

            // Everything after a bare rule is the app's instructions, not its changelog.
            if (line == "---" || line == "***" || line == "___") break;

            if (line.Length == 0)
            {
                kept.Add("");
                continue;
            }

            if (line.All(c => c == '=' || c == '-' || c == '_')) continue;

            if (line.StartsWith("#", StringComparison.Ordinal)) line = line.TrimStart('#').Trim();
            if (line.Length == 0) continue;

            // The body opens with its own version heading, which the line above already says.
            if (version.Length > 0 && (line == version || line == "# " + version)) continue;

            kept.Add(line);
        }

        return string.Join("\n", kept).Trim();
    }

    private static TextBlock Body(string text) => new()
    {
        Text = text,
        Style = Style("TextBodyStyle"),
        TextWrapping = TextWrapping.Wrap,
        IsTextSelectionEnabled = true
    };

    private static Style? Style(string key) =>
        Application.Current.Resources.TryGetValue(key, out var found) && found is Style style ? style : null;
}

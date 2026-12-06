using System;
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

        foreach (var row in rows)
        {
            var notes = Localization.Pick(row.Notes, row.NotesAr).Trim();
            if (notes.Length == 0) continue;

            var head = row.Title;
            if (!string.IsNullOrWhiteSpace(row.AvailableVersion)) head += " · " + row.AvailableVersion;

            var block = new StackPanel { Spacing = 6 };
            block.Children.Add(new TextBlock
            {
                Text = head,
                Style = Style("TextTitleStyle"),
                TextWrapping = TextWrapping.Wrap
            });
            block.Children.Add(Body(notes));
            Host.Children.Add(block);
        }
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

using System;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using VideoAssets.Services;

namespace VideoAssets.Pages;

/// <summary>Every scene that has words on it, in one place, so a note is findable without hunting.</summary>
public sealed partial class NotesPage : Page, IPageRefresh
{
    public NotesPage()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            Loc.Apply(this);
            Refresh();
        };
    }

    public void Refresh()
    {
        try
        {
            Cards.Children.Clear();

            var index = Workspace.Current;
            if (index is null)
            {
                Nothing.Visibility = Visibility.Visible;
                Subtitle.Text = Loc.T("No project open.");
                return;
            }

            Subtitle.Text = Loc.F("{0} \u00b7 {1} scenes with words", index.Name, index.Scenes.Count(s => !string.IsNullOrWhiteSpace(s.Note) || !string.IsNullOrWhiteSpace(s.Script)));

            var written = index.Scenes
                .Where(s => !string.IsNullOrWhiteSpace(s.Note) || !string.IsNullOrWhiteSpace(s.Script))
                .OrderBy(s => s.Key, StringComparer.OrdinalIgnoreCase)
                .ToList();

            Nothing.Visibility = written.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            var i = 0;
            foreach (var scene in written)
            {
                Cards.Children.Add(Card(scene.Key, scene.Note, scene.Script, i++));
            }
        }
        catch (Exception ex)
        {
            Log.Error("Notes: the page could not be filled", ex);
        }
    }

    private FrameworkElement Card(string scene, string note, string script, int index)
    {
        var stack = new StackPanel { Spacing = 6 };

        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        head.Children.Add(new TextBlock
        {
            Text = scene,
            FontSize = 12.5,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold
        });

        var open = new Button
        {
            Content = Loc.T("Open scene"),
            FontSize = 11,
            Height = 22,
            Padding = new Thickness(8, 0, 8, 0),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderThickness = new Thickness(0)
        };
        open.Click += (_, _) => App.Main?.ShowScene(scene);
        Grid.SetColumn(open, 1);
        head.Children.Add(open);

        stack.Children.Add(head);

        if (!string.IsNullOrWhiteSpace(note))
        {
            stack.Children.Add(new TextBlock
            {
                Text = note,
                FontSize = 11.8,
                TextWrapping = TextWrapping.Wrap,
                Foreground = (Brush)Application.Current.Resources["TextFillColorPrimaryBrush"]
            });
        }

        if (!string.IsNullOrWhiteSpace(script))
        {
            var first = script.Replace("\r\n", "\n").Split('\n').FirstOrDefault(l => !string.IsNullOrWhiteSpace(l)) ?? "";
            stack.Children.Add(new TextBlock
            {
                Text = first,
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"]
            });
        }

        var card = new Border
        {
            Padding = new Thickness(13, 11, 13, 12),
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
            Background = (Brush)Application.Current.Resources["CardBackgroundFillColorDefaultBrush"],
            Child = stack
        };

        Motion.Reveal(card, index);
        return card;
    }
}

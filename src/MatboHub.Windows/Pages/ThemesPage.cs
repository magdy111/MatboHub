using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Matbo.Design;
using MatboHub.Services;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace MatboHub.Pages;

/// <summary>
/// The page he chooses the Hub's colours on: the page itself (dark or light), the accent, and a
/// colour taken from one of his apps' card pictures. All three are the same choice - a page built
/// from a palette - so they live on one page and are remembered in one setting.
/// </summary>
public sealed partial class ThemesPage : Page
{
    private readonly StackPanel _body = new() { Spacing = 24 };
    private readonly StackPanel _appsRow = new() { Orientation = Orientation.Horizontal, Spacing = 12 };

    public ThemesPage()
    {
        // Every step is written down before it runs, because the page has been dying inside
        // native XAML where no exception reaches us: the last step in the log is the one that
        // kills it.
        Log.Info("Themes: building, 1 of 6, the page itself");
        InitializeComponent();
        FlowDirection = Localization.Direction;
        Background = new SolidColorBrush(Palette.Bg);
        Padding = new Thickness(24, 20, 24, 24);
        Content = new ScrollViewer
        {
            Content = _body,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };

        Log.Info("Themes: building, 2 of 6, the words");
        Build();

        Log.Info("Themes: building, 6 of 6, the app colours");
        _ = LoadAppColoursAsync();
        Log.Info("Themes: built");
    }

    private void Build()
    {
        _body.Children.Clear();

        Log.Info("Themes: building, 3 of 6, the heading");
        _body.Children.Add(new TextBlock
        {
            Text = Localization.T("themes.title"),
            FontSize = Tokens.TypeHeadlineSize,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Palette.Text)
        });
        _body.Children.Add(new TextBlock
        {
            Text = Localization.T("themes.sub"),
            FontSize = Tokens.TypeBodySize,
            Foreground = new SolidColorBrush(Palette.TextMuted),
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 720
        });

        Log.Info("Themes: building, 4 of 6, the two pages");
        _body.Children.Add(Section(Localization.T("themes.page"), new[]
        {
            ChoiceCard(Localization.T("themes.dark"), ThemeSpec.Dark, ThemeStore.Dark),
            ChoiceCard(Localization.T("themes.light"), ThemeSpec.LightDefault, ThemeStore.Light),
        }));

        Log.Info("Themes: building, 5 of 6, the accents");
        _body.Children.Add(Section(Localization.T("themes.accent"), AccentSwatches()));

        var note = new TextBlock
        {
            Text = Localization.T("themes.fromapp.note"),
            FontSize = Tokens.TypeCaptionSize,
            Foreground = new SolidColorBrush(Palette.TextDim),
            TextWrapping = TextWrapping.Wrap
        };
        _body.Children.Add(Section(Localization.T("themes.fromapp"), new UIElement[] { note }, _appsRow));
    }

    private FrameworkElement Section(string title, IEnumerable<UIElement> items, Panel? extra = null)
    {
        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = Tokens.TypeTitleSize,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Palette.Text)
        });

        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        foreach (var item in items) row.Children.Add(item);
        panel.Children.Add(row);
        if (extra is not null) panel.Children.Add(extra);
        return panel;
    }

    /// <summary>One page, drawn as it would look: its own background, a card on it, and two lines.</summary>
    private FrameworkElement ChoiceCard(string label, ThemeSpec spec, string id)
    {
        var active = IsActive(id);

        var inside = new StackPanel { Spacing = 8 };
        inside.Children.Add(new Border
        {
            Height = 34,
            CornerRadius = new CornerRadius(6),
            Background = new SolidColorBrush(Palette.Of(spec.Card))
        });
        inside.Children.Add(Bar(96, 6, Palette.Of(spec.Text)));
        inside.Children.Add(Bar(64, 6, Palette.Of(spec.TextMuted)));

        var preview = new Border
        {
            Height = 92,
            Width = 168,
            CornerRadius = new CornerRadius(Tokens.RadiusCard),
            Background = new SolidColorBrush(Palette.Of(spec.Bg)),
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(Palette.Of(spec.Border)),
            Padding = new Thickness(12),
            Child = inside
        };

        var stack = new StackPanel { Spacing = 8 };
        stack.Children.Add(preview);
        stack.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = Tokens.TypeBodySize,
            Foreground = new SolidColorBrush(Palette.Text)
        });
        if (active)
        {
            stack.Children.Add(new TextBlock
            {
                Text = Localization.T("themes.active"),
                FontSize = Tokens.TypeCaptionSize,
                Foreground = new SolidColorBrush(Palette.Accent)
            });
        }

        var host = new Button
        {
            Content = stack,
            Background = new SolidColorBrush(active ? Palette.Surface : Palette.Card),
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(active ? Palette.Accent : Palette.Border),
            CornerRadius = new CornerRadius(Tokens.RadiusCard),
            Padding = new Thickness(12)
        };
        host.Click += (_, _) => Choose(id, spec);
        // The card is drawn rather than written, so its name is put on it here: what it is,
        // and the word that says this is the one in use.
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(
            host, active ? label + ", " + Localization.T("themes.active") : label);
        return host;
    }

    private static Border Bar(double width, double height, Color colour) => new()
    {
        Width = width,
        Height = height,
        CornerRadius = new CornerRadius(height / 2),
        Background = new SolidColorBrush(colour),
        HorizontalAlignment = HorizontalAlignment.Left
    };

    /// <summary>
    /// The accent is one colour laid over the page he is already on. The ink on top of it is
    /// chosen by contrast, so a light accent gets dark ink and a dark one gets white.
    /// </summary>
    private IEnumerable<UIElement> AccentSwatches()
    {
        var accents = new[]
        {
            "#C8703D", "#45A1BB", "#9B3EB7", "#216A84", "#3E8E5A", "#B4553F", "#C7A24A"
        };

        for (var i = 0; i < accents.Length; i++)
        {
            var chosen = accents[i];
            var swatch = new Button
            {
                Width = 44,
                Height = 44,
                CornerRadius = new CornerRadius(22),
                Background = new SolidColorBrush(Palette.Of(chosen)),
                BorderThickness = new Thickness(1),
                BorderBrush = new SolidColorBrush(Palette.Border),
                Padding = new Thickness(0)
            };
            swatch.Click += (_, _) => ChooseAccent(chosen);
            // A colour is nothing to a screen reader. It is named for what it is and told where
            // it sits among the others, so the seventh swatch is "Accent, 7 of 7".
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(swatch, Localization.T("themes.accent"));
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetPositionInSet(swatch, i + 1);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetSizeOfSet(swatch, accents.Length);
            yield return swatch;
        }
    }

    /// <summary>
    /// One tile per app, painted with the colour of that app's card picture. A card that cannot be
    /// read is left out rather than shown in a colour it does not have.
    /// </summary>
    private async Task LoadAppColoursAsync()
    {
        try
        {
            if (App.Updates.Rows.Count == 0) App.Updates.PrimeFromRegistry();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in App.Updates.Rows)
            {
                if (!seen.Add(row.Id)) continue;
                var colour = await IconColours.OfCardAsync(row);
                if (colour is null) continue;

                var seed = PaletteMath.ToHex(new PaletteMath.Rgb(colour.Value.R, colour.Value.G, colour.Value.B));
                var stack = new StackPanel { Spacing = 8 };
                stack.Children.Add(new Border
                {
                    Height = 40,
                    Width = 120,
                    CornerRadius = new CornerRadius(6),
                    Background = new SolidColorBrush(colour.Value)
                });
                stack.Children.Add(new TextBlock
                {
                    Text = row.Title,
                    FontSize = Tokens.TypeBodySize,
                    Foreground = new SolidColorBrush(Palette.Text)
                });

                var appId = row.Id;
                var chosenSeed = seed;
                var tile = new Button
                {
                    Content = stack,
                    Background = new SolidColorBrush(Palette.Card),
                    BorderThickness = new Thickness(1),
                    BorderBrush = new SolidColorBrush(Palette.Border),
                    CornerRadius = new CornerRadius(Tokens.RadiusCard),
                    Padding = new Thickness(12)
                };
                tile.Click += (_, _) => ChooseTint(appId, chosenSeed);
                // The tile is a colour and the app's name; the name a screen reader gets says
                // what pressing it does with that colour.
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(
                    tile, Localization.T("themes.fromapp") + ": " + row.Title);
                _appsRow.Children.Add(tile);
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Themes: the app colours could not be read ({ex.Message})");
        }
    }

    private static bool IsActive(string id)
    {
        var specId = Palette.Spec.Id;
        var tinted = specId.StartsWith("tint:", StringComparison.Ordinal);
        if (id == ThemeStore.Dark) return !tinted && !Palette.IsLight;
        if (id == ThemeStore.Light) return !tinted && Palette.IsLight;
        return string.Equals(specId, id, StringComparison.Ordinal);
    }

    private void Choose(string id, ThemeSpec spec)
    {
        ThemeStore.Choose(SettingsStore.Load(), id, "", "");
        App.Main?.ApplyTheme(spec);
    }

    private void ChooseAccent(string hex)
    {
        var spec = Palette.Spec.Clone();
        var chosen = PaletteMath.AccentAndInk(
            PaletteMath.Parse(hex),
            PaletteMath.Parse(spec.Bg),
            spec.Light);
        spec.Accent = PaletteMath.ToHex(chosen.Accent);
        spec.AccentInk = chosen.Ink;
        spec.Id = Palette.IsLight ? ThemeStore.Light : ThemeStore.Dark;
        ThemeStore.Choose(SettingsStore.Load(), spec.Id, "", "");
        App.Main?.ApplyTheme(spec);
    }

    private void ChooseTint(string appId, string seed)
    {
        var id = ThemeStore.TintId(appId, false);
        var spec = ThemeStore.Choose(SettingsStore.Load(), id, seed, appId);
        App.Main?.ApplyTheme(spec);
    }
}

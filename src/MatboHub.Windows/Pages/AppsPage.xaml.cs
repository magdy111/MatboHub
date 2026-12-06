using System;
using Matbo.Design;
using System.Collections.Generic;
using MatboHub.Models;
using MatboHub.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Text;

namespace MatboHub.Pages;

public sealed partial class AppsPage : Page
{
    private enum Filter
    {
        All,
        Installed,
        Updates
    }

    private Filter _filter = Filter.All;

    public AppsPage()
    {
        InitializeComponent();

        // The whole page follows the language, not only its words.
        FlowDirection = Localization.Direction;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Localization.Apply(this);

        App.Updates.StateChanged += OnUpdatesChanged;
        ShellState.Changed += OnStateChanged;

        // Typing in the search box has to redraw at once; a background check can wait for the
        // pointer to leave the list, so a card never swaps under the cursor mid-click.
        PointerEntered += (_, _) => _pointerInside = true;
        PointerExited += (_, _) =>
        {
            _pointerInside = false;
            if (!_rebuildPending) return;
            _rebuildPending = false;
            Build();
        };

        // One line, shown once, when an update had to be put back: which version he is on now.
        var notice = HealthWatch.ReadNotice();
        if (!string.IsNullOrEmpty(notice))
        {
            StatusBar.Title = notice;
            StatusBar.Message = "";
            StatusBar.Severity = InfoBarSeverity.Warning;
            StatusBar.IsOpen = true;
            HealthWatch.ClearNotice();
        }

        Build();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        App.Updates.StateChanged -= OnUpdatesChanged;
        ShellState.Changed -= OnStateChanged;
    }

    private bool _pointerInside;
    private bool _rebuildPending;

    private void OnStateChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(Build);

    private void OnUpdatesChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(() =>
    {
        if (_pointerInside)
        {
            _rebuildPending = true;
            return;
        }

        Build();
    });

    private void Chip_Click(object sender, RoutedEventArgs e)
    {
        _filter = ReferenceEquals(sender, InstalledChip)
            ? Filter.Installed
            : ReferenceEquals(sender, UpdatesChip)
                ? Filter.Updates
                : Filter.All;

        AllChip.IsChecked = _filter == Filter.All;
        InstalledChip.IsChecked = _filter == Filter.Installed;
        UpdatesChip.IsChecked = _filter == Filter.Updates;

        Build();
    }

    private void Build()
    {
        Body.Children.Clear();

        if (App.Updates.Rows.Count == 0) App.Updates.PrimeFromRegistry();

        var shown = new List<AppRow>();
        foreach (var row in App.Updates.Rows)
        {
            // A word from what the app does, or from what its release says changed, finds it too.
            if (!ShellState.Matches(row.Title, row.Description, row.Notes, row.NotesAr)) continue;

            var keep = _filter switch
            {
                Filter.Installed => !string.IsNullOrEmpty(row.InstalledVersion),
                Filter.Updates => row.HasUpdate,
                _ => true
            };

            if (keep) shown.Add(row);
        }

        if (shown.Count == 0)
        {
            Body.Children.Add(new TextBlock
            {
                Text = Localization.T("apps.nothing"),
                Opacity = 0.7,
                FontSize = Tokens.TypeBodySize,
                Margin = Tokens.MarginTopXs
            });
        }
        else
        {
            Body.Children.Add(CardsGrid(shown));
        }

        if (BuilderGate.IsUnlocked())
        {
            Body.Children.Add(SectionHead(Localization.T("apps.built"), Localization.T("home.openbuilder"),
                () => App.Main?.ShowBuilder()));
            var built = LocalCatalog.All();
            Body.Children.Add(built.Count == 0 ? BuiltEmpty() : BuiltList(built));
        }

        Body.Children.Add(Strip());

        if (HomeSections.Recent(App.Updates.Rows, OpenApp) is { } recent) Body.Children.Add(recent);
    }

    private void OpenApp(AppRow row)
    {
        if (!string.IsNullOrEmpty(row.Id)) Frame.Navigate(typeof(AppDetailPage), row.Id);
    }

    private FrameworkElement CardsGrid(List<AppRow> rows)
    {
        var grid = new Microsoft.UI.Xaml.Controls.Grid { ColumnSpacing = Tokens.SpaceL, RowSpacing = Tokens.SpaceL };

        const int columns = 3;
        var rowCount = (rows.Count + columns - 1) / columns;

        // A single app takes two thirds of the width and starts from the left, instead of
        // sitting in the first third with two thirds of the page empty beside it.
        var span = rows.Count == 1 ? 2 : 1;

        for (var c = 0; c < Math.Min(columns, rows.Count); c++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }

        for (var r = 0; r < rowCount; r++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }

        for (var i = 0; i < rows.Count; i++)
        {
            var card = AppCard.Build(rows[i], OpenApp, artStyle: AppCard.CardArt.Art);
            Microsoft.UI.Xaml.Controls.Grid.SetColumn(card, i % columns);
            Microsoft.UI.Xaml.Controls.Grid.SetRow(card, i / columns);
            Microsoft.UI.Xaml.Controls.Grid.SetColumnSpan(card, span);
            grid.Children.Add(card);
            Motion.Reveal(card, i);
        }

        return grid;
    }

    private FrameworkElement SectionHead(string title, string link, Action onClick)
    {
        var grid = new Microsoft.UI.Xaml.Controls.Grid { Margin = Tokens.SectionHeadingMargin };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var heading = new TextBlock { Text = title, FontSize = Tokens.TypeTitleSize, FontWeight = Tokens.TypeTitleFontWeight };
        Microsoft.UI.Xaml.Controls.Grid.SetColumn(heading, 0);
        grid.Children.Add(heading);

        var button = new HyperlinkButton { Content = link, Padding = new Thickness(0) };
        button.Click += (_, _) => onClick();
        Microsoft.UI.Xaml.Controls.Grid.SetColumn(button, 1);
        grid.Children.Add(button);

        return grid;
    }

    /// <summary>
    /// The apps the Builder made on this PC. The section used to say they would show up here and
    /// then never list them, so a built app was only findable in the Builder. A card opens the
    /// Builder, where an app that has no repository is managed.
    /// </summary>
    private FrameworkElement BuiltList(System.Collections.Generic.List<LocalApp> apps)
    {
        var stack = new StackPanel { Spacing = Tokens.SpaceS };
        foreach (var app in apps)
        {
            var border = new Border
            {
                CornerRadius = new CornerRadius(Tokens.RadiusCard),
                BorderThickness = new Thickness(1),
                Padding = Tokens.CardPadding,
                Background = AppCard.Background(),
                BorderBrush = AppCard.Stroke()
            };

            var text = new StackPanel { Spacing = Tokens.SpaceXs };
            text.Children.Add(new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(app.Name) ? app.Id : app.Name,
                FontSize = Tokens.TypeTitleSize,
                FontWeight = Tokens.TypeTitleFontWeight
            });
            text.Children.Add(new TextBlock
            {
                Text = BuiltAppsText.Line(app.Version, app.BuiltAt),
                FontSize = Tokens.TypeCaptionSize,
                Opacity = 0.72
            });

            border.Child = text;
            border.Tapped += (_, _) => App.Main?.ShowBuilder();
            stack.Children.Add(border);
        }

        return stack;
    }

    private FrameworkElement BuiltEmpty()
    {
        var border = new Border
        {
            CornerRadius = new CornerRadius(Tokens.RadiusCard),
            BorderThickness = new Thickness(1),
            Padding = Tokens.CardPadding,
            Background = AppCard.Background(),
            BorderBrush = AppCard.Stroke()
        };

        var text = new StackPanel { Spacing = Tokens.SpaceXs };
        text.Children.Add(new TextBlock
        {
            Text = Localization.T("apps.builtempty"),
            FontSize = Tokens.TypeTitleSize,
            FontWeight = Tokens.TypeTitleFontWeight
        });
        text.Children.Add(new TextBlock
        {
            Text = Localization.T("apps.builtempty.sub"),
            FontSize = Tokens.TypeCaptionSize,
            Opacity = 0.72,
            TextWrapping = TextWrapping.Wrap
        });

        border.Child = text;
        return border;
    }

    private FrameworkElement Strip()
    {
        var border = new Border
        {
            CornerRadius = new CornerRadius(Tokens.RadiusCard),
            BorderThickness = new Thickness(1),
            Padding = Tokens.CardPaddingCompact,
            Margin = Tokens.MarginTopXl,
            Background = AppCard.Background(),
            BorderBrush = AppCard.Stroke()
        };

        var grid = new Microsoft.UI.Xaml.Controls.Grid { ColumnSpacing = Tokens.SpaceM };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var tick = new FontIcon
        {
            Glyph = App.Updates.UpdateCount > 0 ? "\uE895" : "\uE73E",
            FontSize = Tokens.IconS,
            VerticalAlignment = VerticalAlignment.Center
        };
        Microsoft.UI.Xaml.Controls.Grid.SetColumn(tick, 0);
        grid.Children.Add(tick);

        var text = new StackPanel { Spacing = Tokens.SpaceXs, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock
        {
            Text = App.Updates.UpdateCount > 0
                ? $"{Localization.T("nav.updates")} · {App.Updates.UpdateCount}"
                : Localization.T("home.uptodate"),
            FontSize = Tokens.TypeTitleSize,
            FontWeight = Tokens.TypeTitleFontWeight
        });
        text.Children.Add(new TextBlock
        {
            Text = App.Updates.LastGoodCheck is { } when
                ? string.Format(Localization.T("shell.checked"), when.ToString("HH:mm"))
                : Localization.T("updates.never"),
            FontSize = Tokens.TypeCaptionSize,
            Opacity = 0.7
        });
        Microsoft.UI.Xaml.Controls.Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        var check = new Button { Content = Localization.T("action.checknow"), VerticalAlignment = VerticalAlignment.Center };
        check.Click += async (_, _) => await App.Updates.CheckAsync(force: true);
        Microsoft.UI.Xaml.Controls.Grid.SetColumn(check, 2);
        grid.Children.Add(check);

        border.Child = grid;
        return border;
    }
}

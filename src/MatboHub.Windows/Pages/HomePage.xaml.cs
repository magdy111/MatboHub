using System;
using Matbo.Design;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using MatboHub.Models;
using MatboHub.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Text;

namespace MatboHub.Pages;

public sealed partial class HomePage : Page
{
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _scrollSettle;

    private void ScrollSettled(Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object args)
    {
        sender.Stop();
        PerfProbe.End();
    }

    public HomePage()
    {
        InitializeComponent();

        // The whole page follows the language, not only its words.
        FlowDirection = Localization.Direction;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private bool _pointerInside;
    private bool _rebuildPending;

    /// <summary>The featured card and the row cards of the render that is on screen, kept so
    /// the layout numbers written to the log are about what was actually drawn.</summary>
    private FrameworkElement? _hero;
    private readonly List<(string Id, FrameworkElement Card)> _rowCards = new();
    private double _loggedWidth = double.NaN;

    /// <summary>What has already been brought in, so nothing animates twice.</summary>
    private readonly HashSet<FrameworkElement> _revealed = new();

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Localization.Apply(this);
        App.Updates.StateChanged += OnStateChanged;

        // The rows are rebuilt when a check lands. Doing that while the pointer is over the
        // list swaps the card under the cursor mid-hover and can move a click onto another
        // app, so the rebuild waits here until the pointer leaves.
        // A window that is resized without a rebuild still gets one set of numbers, and only
        // when the width really moved, so dragging the edge does not fill the log.
        SizeChanged += (_, _) =>
        {
            if (!double.IsNaN(_loggedWidth) && Math.Abs(ActualWidth - _loggedWidth) < 40) return;
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, LogLayout);
        };

        // Elements come in as they reach the screen, the way the Store does it. The check is
        // cheap and runs only on scroll, and a block that has been shown is never shown again,
        // so a fast scroll is not slowed by anything here.
        HomeScroll.ViewChanged += (_, _) => RevealVisible();

        // Frame times while the page actually scrolls. The measurement starts with the first
        // movement and is read out once the scroll has been still for a moment, so it covers the
        // whole gesture rather than the last step of it.
        HomeScroll.ViewChanged += (_, _) =>
        {
            PerfProbe.Begin("scroll");
            _scrollSettle ??= DispatcherQueue.CreateTimer();
            _scrollSettle.Interval = TimeSpan.FromMilliseconds(700);
            _scrollSettle.IsRepeating = false;
            _scrollSettle.Tick -= ScrollSettled;
            _scrollSettle.Tick += ScrollSettled;
            _scrollSettle.Stop();
            _scrollSettle.Start();
        };

        PointerEntered += (_, _) => _pointerInside = true;
        PointerExited += (_, _) =>
        {
            _pointerInside = false;
            if (!_rebuildPending) return;
            _rebuildPending = false;
            Build();
        };

        Build();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        App.Updates.StateChanged -= OnStateChanged;
    }

    private void OnStateChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(() =>
    {
        // Nothing on screen yet means nothing can be swapped under the pointer, so the first
        // fill is never held back.
        if (_pointerInside && _rowCards.Count > 0)
        {
            _rebuildPending = true;
            return;
        }

        Build();
    });

    private void Build()
    {
        Body.Children.Clear();
        _revealed.Clear();
        _rowCards.Clear();
        _hero = null;
        _loggedWidth = double.NaN;

        // A page that paints before the service has built its first rows asks for them here,
        // from the compiled-in list, instead of sitting on a spinner until a check answers.
        if (App.Updates.Rows.Count == 0) App.Updates.PrimeFromRegistry();

        if (App.Updates.Rows.Count == 0)
        {
            // Nothing known yet: say so instead of showing an empty page that looks broken.
            Body.Children.Add(LoadingCard());
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, LogLayout);
            return;
        }

        AppRow? featured = null;
        foreach (var row in App.Updates.Rows)
        {
            if (featured is null) featured = row;
        }

        var carousel = HeroCarousel.TryCreate(App.Updates.Rows, OpenApp);
        if (carousel is not null)
        {
            _hero = carousel;
            Body.Children.Add(carousel);
        }
        else if (featured is not null)
        {
            Body.Children.Add(Hero(featured));
        }

        // The Store's home page, in its order: the hero, then titled rows of picture cards that
        // scroll sideways, then the whole list. A row with nothing in it is not drawn.
        // The first row that actually draws is the wide one: that is the row he lands on, and
        // wide is the treatment he chose for it. Every row under it is the 4:3 card.
        // Every row under the hero is the near-square card, including a row that holds one app:
        // one card at the row's column width, at the start edge, with the rest of the row empty.
        // The wide shape belongs to the hero alone.
        void Row(string title, System.Collections.Generic.List<AppRow> list, Action seeAll)
        {
            var element = HomeSections.CardRow(title, list, OpenApp, seeAll, wide: false);
            if (element is null) return;
            Body.Children.Add(element);
        }

        Row(Localization.T("home.section.updates"),
            App.Updates.Rows.Where(r => r.HasUpdate).ToList(), () => Open("updates"));

        Row(Localization.T("home.section.installed"),
            App.Updates.Rows.Where(r => !string.IsNullOrEmpty(r.InstalledVersion)).ToList(), () => Open("apps"));

        foreach (var group in ByCategory(App.Updates.Rows))
        {
            Row(group.Title, group.Rows, () => Open("apps"));
        }

        Body.Children.Add(SectionHead(Localization.T("home.yourapps"), Localization.T("home.seeall"), () => Open("apps")));
        Body.Children.Add(Cards());

        Body.Children.Add(Strip());

        if (HomeSections.FirstRunHint(() => Open("apps")) is { } hint) Body.Children.Add(hint);

        if (BuilderGate.IsUnlocked())
        {
            Body.Children.Add(SectionHead(Localization.T("home.buildtitle"), Localization.T("home.openbuilder"),
                () => App.Main?.ShowBuilder()));
            Body.Children.Add(BuilderCard());
        }

        // Once the layout has run, not before: at this point every ActualWidth is still zero.
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, LogLayout);
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, RevealVisible);
    }

    /// <summary>
    /// Brings in the blocks that have just reached the screen, one after another, with the same
    /// fade and rise the rest of the Hub uses. Reduced motion turns it off, and nothing is
    /// animated that is already showing, so scrolling never waits on it.
    /// </summary>
    private void RevealVisible()
    {
        if (!Motion.Enabled) return;

        var top = HomeScroll.VerticalOffset;
        var bottom = top + HomeScroll.ViewportHeight;
        var stagger = 0;

        foreach (var child in Body.Children)
        {
            if (child is not FrameworkElement element) continue;
            if (_revealed.Contains(element)) continue;

            try
            {
                var y = element.TransformToVisual(Body).TransformPoint(new Windows.Foundation.Point(0, 0)).Y;
                if (y > bottom) continue;
                if (y + element.ActualHeight < top) continue;
            }
            catch
            {
                continue;
            }

            Motion.Reveal(element, stagger++);
            _revealed.Add(element);
        }
    }

    /// <summary>
    /// The numbers behind what the page looks like, written to the log once per render: the
    /// window and the rasterization scale, whether the page is wider than its viewport, and
    /// where each card actually landed. It exists so a report from a machine we cannot see
    /// carries measurements instead of a photograph. Nothing here is read on another page.
    /// </summary>
    private void LogLayout()
    {
        try
        {
            var root = XamlRoot;
            if (root is null) return;

            var width = ActualWidth;
            Log.Info($"Layout: window {root.Size.Width:0.#} x {root.Size.Height:0.#} DIP, " +
                     $"scale {root.RasterizationScale:0.##}, page {width:0.#} x {ActualHeight:0.#}, " +
                     $"language {(Localization.IsArabic ? "ar" : "en")}");
            Log.Info($"Layout: scroll viewport {HomeScroll.ViewportWidth:0.#}, extent {HomeScroll.ExtentWidth:0.#}, " +
                     $"horizontal overflow {HomeScroll.ScrollableWidth:0.#}");

            if (_hero is not null) Log.Info(Describe("featured", _hero));
            foreach (var (id, card) in _rowCards) Log.Info(Describe(id, card));

            _loggedWidth = width;
        }
        catch (Exception ex)
        {
            Log.Warn($"Layout: the numbers could not be read ({ex.Message})");
        }
    }

    private string Describe(string id, FrameworkElement element)
    {
        var x = 0.0;
        var y = 0.0;

        try
        {
            var point = element.TransformToVisual(this).TransformPoint(new Windows.Foundation.Point(0, 0));
            x = point.X;
            y = point.Y;
        }
        catch (Exception)
        {
            // an element that is not in the tree yet; the sizes below are still worth having
        }

        return $"Layout: {id} {element.ActualWidth:0.#} x {element.ActualHeight:0.#} at {x:0.#},{y:0.#}, " +
               $"ends at {x + element.ActualWidth:0.#}";
    }

    private void Open(string tag)
    {
        if (tag == "apps") App.Main?.ShowApps();
    }

    private void OpenApp(AppRow row)
    {
        if (!string.IsNullOrEmpty(row.Id)) Frame.Navigate(typeof(AppDetailPage), row.Id);
    }

    private FrameworkElement Hero(AppRow row)
    {
        var gradient = new LinearGradientBrush
        {
            StartPoint = new Windows.Foundation.Point(0, 0),
            EndPoint = new Windows.Foundation.Point(1, 0.6)
        };
        gradient.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(255, 0xB8, 0x4A, 0x1B), Offset = 0 });
        gradient.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(255, 0xD8, 0x62, 0x2A), Offset = 0.5 });
        gradient.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(255, 0xE8, 0x8B, 0x4E), Offset = 1 });

        var border = new Border
        {
            CornerRadius = new CornerRadius(Tokens.RadiusCard),
            MinHeight = 190,
            Background = gradient,
            Padding = Tokens.InsetXxl
        };

        // Three columns, and the middle one is the reason this card cannot break: the text
        // keeps a readable measure at one end, the icon sits at the other, and every spare
        // pixel goes into the empty column between them. Nothing in here is measured with an
        // unbounded width, so nothing can push the card past the page.
        var grid = new Grid { ColumnSpacing = Tokens.SpaceXxl };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var text = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Spacing = Tokens.SpaceS,
            MaxWidth = 780
        };

        text.Children.Add(new TextBlock
        {
            Text = Localization.T("home.featured").ToUpperInvariant(),
            FontSize = Tokens.TypeBodySize,
            CharacterSpacing = 120,
            Foreground = new SolidColorBrush(Microsoft.UI.Colors.White),
            Opacity = 0.85
        });
        text.Children.Add(new TextBlock
        {
            Text = row.Title,
            FontSize = Tokens.TypeHeadlineSize,
            FontWeight = Tokens.TypeHeadlineFontWeight,
            Foreground = new SolidColorBrush(Microsoft.UI.Colors.White),
            TextWrapping = TextWrapping.Wrap
        });
        text.Children.Add(new TextBlock
        {
            Text = row.Description,
            FontSize = Tokens.TypeBodySize,
            TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(Microsoft.UI.Colors.White),
            Opacity = 0.93
        });

        // The label is a TextBlock with its own colour. A Foreground set on the button itself
        // is replaced by the button template states, which is why this drew as a white box
        // with white text on it.
        var action = new Button
        {
            Background = new SolidColorBrush(Microsoft.UI.Colors.White),
            BorderThickness = new Thickness(0),
            Margin = Tokens.MarginTopM,
            Padding = Tokens.ButtonPadding,
            HorizontalAlignment = HorizontalAlignment.Left,
            Content = new TextBlock
            {
                Text = AppCard.ActionLabel(row),
                FontSize = Tokens.TypeTitleSize,
                FontWeight = Tokens.TypeTitleFontWeight,
                Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0xA8, 0x40, 0x1A))
            }
        };
        action.Click += (_, _) => AppCard.RunPrimary(row, OpenApp);
        text.Children.Add(action);

        Grid.SetColumn(text, 0);
        grid.Children.Add(text);

        var icon = new Border
        {
            Width = 92,
            Height = 92,
            CornerRadius = new CornerRadius(Tokens.RadiusTile),
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(40, 255, 255, 255)),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new FontIcon
            {
                Glyph = "\uE7B8",
                FontSize = Tokens.IconXl,
                Foreground = new SolidColorBrush(Microsoft.UI.Colors.White)
            }
        };
        Grid.SetColumn(icon, 2);
        grid.Children.Add(icon);

        border.Child = grid;
        _hero = border;
        return border;
    }
    /// <summary>What the page shows for the moment before the first answer exists.</summary>
    private FrameworkElement LoadingCard()
    {
        var border = new Border
        {
            CornerRadius = new CornerRadius(Tokens.RadiusCard),
            BorderThickness = new Thickness(1),
            Padding = Tokens.InsetXxl,
            Background = AppCard.Background(),
            BorderBrush = AppCard.Stroke()
        };

        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = Tokens.SpaceL,
            VerticalAlignment = VerticalAlignment.Center
        };
        panel.Children.Add(new ProgressRing { IsActive = true, Width = 22, Height = 22 });
        panel.Children.Add(new TextBlock
        {
            Text = Localization.T("home.loading"),
            FontSize = Tokens.TypeBodySize,
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = 0.8
        });

        border.Child = panel;
        return border;
    }

    private void AddRow(FrameworkElement? row)
    {
        if (row is not null) Body.Children.Add(row);
    }

    /// <summary>
    /// The apps grouped by the category each one carries in the registry, in a fixed order so
    /// the page does not reshuffle itself, and only for categories that have an app in them.
    /// </summary>
    private static List<(string Title, List<AppRow> Rows)> ByCategory(IReadOnlyList<AppRow> rows)
    {
        var order = new List<string>();
        var map = new Dictionary<string, List<AppRow>>(StringComparer.OrdinalIgnoreCase);

        foreach (var row in rows)
        {
            var entry = AppRegistry.All.FirstOrDefault(e => string.Equals(e.Id, row.Id, StringComparison.OrdinalIgnoreCase));
            if (entry is null) continue;

            var title = Localization.Pick(entry.Category, entry.CategoryAr);
            if (string.IsNullOrEmpty(title)) continue;

            if (!map.TryGetValue(title, out var list))
            {
                map[title] = list = new List<AppRow>();
                order.Add(title);
            }

            list.Add(row);
        }

        return order.Select(title => (title, map[title])).ToList();
    }

    private FrameworkElement SectionHead(string title, string link, Action onClick)
    {
        var grid = new Grid { Margin = Tokens.SectionHeadingMargin };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var heading = new TextBlock { Text = title, FontSize = Tokens.TypeTitleSize, FontWeight = Tokens.TypeTitleFontWeight, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(heading, 0);
        grid.Children.Add(heading);

        var button = new HyperlinkButton { Content = link, Padding = new Thickness(0), MinHeight = 0, MinWidth = 0, VerticalAlignment = VerticalAlignment.Center };
        button.Click += (_, _) => onClick();
        Grid.SetColumn(button, 1);
        grid.Children.Add(button);

        return grid;
    }

    private FrameworkElement Cards()
    {
        var grid = new Grid { ColumnSpacing = Tokens.SpaceL };

        var index = 0;
        foreach (var row in App.Updates.Rows)
        {
            if (index >= 3) break;

            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            // The card is the picture: the catalog names it and CardPicture fetches it through
            // the same cache the icon uses. Without the style the card draws its empty field and
            // the picture the catalog points at is never asked for.
            var card = AppCard.Build(row, OpenApp, artStyle: AppCard.CardArt.Art);
            Grid.SetColumn(card, index);
            grid.Children.Add(card);
            Motion.Reveal(card, index);
            _rowCards.Add((row.Id, card));
            index++;
        }

        if (index == 0)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.Children.Add(new TextBlock
            {
                Text = Localization.T("shell.never"),
                Opacity = 0.7,
                FontSize = Tokens.TypeBodySize
            });
        }

        return grid;
    }

    private FrameworkElement Strip()
    {
        var border = new Border
        {
            CornerRadius = new CornerRadius(Tokens.RadiusCard),
            BorderThickness = new Thickness(1),
            Padding = Tokens.CardPaddingCompact,
            Margin = Tokens.MarginTopL,
            Background = AppCard.Background(),
            BorderBrush = AppCard.Stroke()
        };

        var grid = new Grid { ColumnSpacing = Tokens.SpaceM };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var tick = new FontIcon
        {
            Glyph = App.Updates.UpdateCount > 0 ? "\uE895" : "\uE73E",
            FontSize = Tokens.IconS,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(tick, 0);
        grid.Children.Add(tick);

        var text = new StackPanel { Spacing = Tokens.SpaceXs, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock
        {
            Text = App.Updates.UpdateCount > 0
                ? string.Format(Localization.T("updates.title")) + $" · {App.Updates.UpdateCount}"
                : Localization.T("home.uptodate"),
            FontSize = Tokens.TypeTitleSize,
            FontWeight = Tokens.TypeTitleFontWeight
        });
        text.Children.Add(new TextBlock
        {
            Text = CheckedLine(),
            FontSize = Tokens.TypeCaptionSize,
            Opacity = 0.7
        });
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        var check = new Button { Content = Localization.T("action.checknow"), VerticalAlignment = VerticalAlignment.Center };
        check.Click += async (_, _) => await App.Updates.CheckAsync(force: true);
        Grid.SetColumn(check, 2);
        grid.Children.Add(check);

        border.Child = grid;
        return border;
    }

    private static string CheckedLine()
    {
        if (App.Updates.IsOffline) return Localization.T("updates.offline.body");

        return App.Updates.LastGoodCheck is { } when
            ? string.Format(Localization.T("shell.checked"), when.ToString("HH:mm"))
            : Localization.T("updates.never");
    }

    private FrameworkElement BuilderCard()
    {
        var border = new Border
        {
            CornerRadius = new CornerRadius(Tokens.RadiusCard),
            BorderThickness = new Thickness(1),
            Padding = Tokens.CardPadding,
            Background = AppCard.Background(),
            BorderBrush = AppCard.Stroke()
        };

        var grid = new Grid { ColumnSpacing = Tokens.SpaceL };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var icon = new Border
        {
            Width = 34,
            Height = 34,
            CornerRadius = new CornerRadius(Tokens.RadiusButton),
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0xED, 0xEF, 0xF2)),
            Child = new FontIcon { Glyph = "\uE7B8", FontSize = Tokens.IconS, Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0x3C, 0x4A, 0x5A)) }
        };
        Grid.SetColumn(icon, 0);
        grid.Children.Add(icon);

        var text = new StackPanel { Spacing = Tokens.SpaceXs, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock
        {
            Text = Localization.T("home.buildcard"),
            FontSize = Tokens.TypeTitleSize,
            FontWeight = Tokens.TypeTitleFontWeight
        });
        text.Children.Add(new TextBlock
        {
            Text = Localization.T("home.buildcard.sub"),
            FontSize = Tokens.TypeCaptionSize,
            Opacity = 0.72,
            TextWrapping = TextWrapping.Wrap
        });
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        var open = new Button { Content = Localization.T("home.openbuilder"), VerticalAlignment = VerticalAlignment.Center };
        open.Click += (_, _) => App.Main?.ShowBuilder();
        Grid.SetColumn(open, 2);
        grid.Children.Add(open);

        border.Child = grid;
        return border;
    }
}

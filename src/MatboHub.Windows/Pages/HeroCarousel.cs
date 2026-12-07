using System;
using System.Collections.Generic;
using System.Linq;
using Matbo.Design;
using MatboHub.Models;
using MatboHub.Services;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace MatboHub.Pages;

/// <summary>
/// The strip at the top of Home: one slide per app that has artwork, a new one every two
/// seconds, in the Store's manner. It stops while the pointer is over it and while the window
/// is not in front, a tap anywhere on a slide opens that app's page, an arrow on each side
/// steps back or forward, wrapping at both ends, and a dot under the billboard jumps straight to
/// its slide and says which one is showing. Built in code from the rows and the artwork the
/// catalog already carries, so there is no list here to keep in step with the apps.
/// </summary>
public sealed class HeroCarousel : Grid
{
    private const int HeightPx = 300;
    private const double DotWidth = 8;
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(2);

    private readonly List<AppRow> _rows;
    private readonly List<FrameworkElement> _slides = new();
    private readonly List<Button> _dots = new();
    private readonly Action<AppRow> _open;
    private readonly Microsoft.UI.Xaml.DispatcherTimer _timer = new() { Interval = Every };
    private int _index;
    private bool _hover;

    /// <summary>Null when no app has anything to show, so the page keeps its single card.</summary>
    public static HeroCarousel? TryCreate(IEnumerable<AppRow> rows, Action<AppRow> open)
    {
        var usable = rows
            .Where(r => !string.IsNullOrEmpty(r.Id) && (!string.IsNullOrWhiteSpace(r.IconUrl) || r.Screenshots.Count > 0))
            .ToList();
        return usable.Count == 0 ? null : new HeroCarousel(usable, open);
    }

    private HeroCarousel(List<AppRow> rows, Action<AppRow> open)
    {
        _rows = rows;
        _open = open;

        // Two rows: the billboard at the height he approved, and the dots on a line of their
        // own under it, so the picture keeps every pixel of that height.
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(HeightPx) });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var stack = new Grid();
        for (var i = 0; i < _rows.Count; i++)
        {
            var slide = Slide(_rows[i]);
            slide.Opacity = i == 0 ? 1 : 0;
            slide.IsHitTestVisible = i == 0;
            if (Motion.Enabled)
            {
                slide.OpacityTransition = new ScalarTransition { Duration = TimeSpan.FromMilliseconds(Motion.Slow) };
                slide.TranslationTransition = new Vector3Transition { Duration = TimeSpan.FromMilliseconds(Motion.Slow) };
            }
            _slides.Add(slide);
            stack.Children.Add(slide);
        }

        // The slides loop both ways: the arrows flank the billboard, and neither edge is a dead end.
        var arrows = new List<FrameworkElement>();
        if (_rows.Count > 1)
        {
            arrows.Add(Arrow(previous: true));
            arrows.Add(Arrow(previous: false));
        }

        // A Grid, because Border is sealed: the rounded frame is the child that holds the slides.
        var frame = new Border
        {
            Height = HeightPx,
            CornerRadius = new CornerRadius(Tokens.RadiusCard),
            Child = stack
        };
        Children.Add(frame);
        foreach (var arrow in arrows)
        {
            Grid.SetRow(arrow, 0);
            Children.Add(arrow);
        }

        if (_rows.Count > 1)
        {
            var dots = Dots();
            Grid.SetRow(dots, 1);
            Children.Add(dots);
        }

        PointerEntered += (_, _) => _hover = true;
        PointerExited += (_, _) => _hover = false;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        _timer.Tick += (_, _) => Advance();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_rows.Count < 2) return;
        _timer.Start();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _timer.Stop();
    }

    /// <summary>
    /// The capture pass only: stop the clock and show one slide, so two pictures of Home taken a
    /// minute apart can be compared on the same slide instead of on whichever one the timer
    /// happened to reach. Nothing calls this outside a capture run.
    /// </summary>
    internal void Pin(int index)
    {
        _timer.Stop();
        if (_slides.Count == 0) return;

        Show(Math.Clamp(index, 0, _slides.Count - 1));
    }

    /// <summary>Pins the first billboard found under this root, for the same reason.</summary>
    public static void CapturePin(DependencyObject root, int index)
    {
        var queue = new Queue<DependencyObject>();
        queue.Enqueue(root);

        while (queue.Count > 0)
        {
            var node = queue.Dequeue();
            if (node is HeroCarousel carousel)
            {
                carousel.Pin(index);
                return;
            }

            var children = VisualTreeHelper.GetChildrenCount(node);
            for (var i = 0; i < children; i++) queue.Enqueue(VisualTreeHelper.GetChild(node, i));
        }
    }

    private void Advance()
    {
        // Nothing moves under the pointer, and nothing runs for a window nobody is looking at.
        if (_hover) return;
        if (App.Main is { IsForeground: false }) return;
        Show((_index + 1) % _slides.Count);
    }

    /// <summary>
    /// One dot per slide, centred under the billboard. A dot is a button rather than a shape: it
    /// takes the keyboard, pressing it jumps to its slide, and a screen reader is told which
    /// slide it leads to, how many there are, and which one is on screen.
    /// </summary>
    private FrameworkElement Dots()
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = Tokens.SpaceS,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, Tokens.SpaceM, 0, 0)
        };

        for (var i = 0; i < _rows.Count; i++)
        {
            var index = i;
            var dot = new Button
            {
                Width = DotWidth,
                Height = DotWidth,
                MinWidth = 0,
                MinHeight = 0,
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(DotWidth / 2),
                BorderThickness = new Thickness(0),
                Background = new SolidColorBrush(Microsoft.UI.Colors.White),
                Opacity = i == _index ? 0.95 : 0.4,
                IsTabStop = true
            };

            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(
                dot, string.Format(Localization.T("hero.slide"), i + 1, _rows.Count));
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetPositionInSet(dot, i + 1);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetSizeOfSet(dot, _rows.Count);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetItemStatus(
                dot, i == _index ? Localization.T("hero.current") : "");

            dot.Click += (_, _) => Show(index);
            _dots.Add(dot);
            row.Children.Add(dot);
        }

        return row;
    }

    private FrameworkElement Arrow(bool previous)
    {
        // Left of the picture goes back and right goes forward, and in an Arabic layout the
        // panel mirrors them, so the glyph is chosen from the side it lands on.
        var onLeft = previous != Localization.IsArabic;
        var button = new Button
        {
            Width = 44,
            Height = 44,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(22),
            BorderThickness = new Thickness(0),
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(120, 0, 0, 0)),
            Foreground = new SolidColorBrush(Microsoft.UI.Colors.White),
            HorizontalAlignment = previous ? HorizontalAlignment.Left : HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(Tokens.SpaceM, 0, Tokens.SpaceM, 0),
            IsTabStop = true,
            Content = new FontIcon { Glyph = onLeft ? "\uE76B" : "\uE76C", FontSize = 16 }
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(
            button, Localization.T(previous ? "hero.prev" : "hero.next"));
        button.Click += (_, _) => Show(previous ? (_index - 1 + _slides.Count) % _slides.Count : (_index + 1) % _slides.Count, previous);
        return button;
    }

    private void Show(int index, bool backwards = false)
    {
        if (index == _index || index < 0 || index >= _slides.Count) return;

        var leaving = _slides[_index];
        var arriving = _slides[index];

        leaving.IsHitTestVisible = false;
        arriving.IsHitTestVisible = true;

        if (Motion.Enabled)
        {
            // The new slide starts just off its place with the transitions lifted, so the start
            // is a position and not an animation, then it settles in the same two hundred odd
            // milliseconds as everything else. The old one fades where it stood.
            var fade = arriving.OpacityTransition;
            var move = arriving.TranslationTransition;
            arriving.OpacityTransition = null;
            arriving.TranslationTransition = null;
            arriving.Opacity = 0;
            arriving.Translation = new System.Numerics.Vector3(backwards ? -56 : 56, 0, 0);
            arriving.OpacityTransition = fade;
            arriving.TranslationTransition = move;

            DispatcherQueue.TryEnqueue(() =>
            {
                arriving.Translation = System.Numerics.Vector3.Zero;
                arriving.Opacity = 1;
            });
        }
        else
        {
            arriving.Opacity = 1;
        }

        leaving.Opacity = 0;

        // The dots say which slide is on screen: the current one is brighter and wider, and a
        // screen reader is told so when the slide changes on its own.
        if (_dots.Count == _slides.Count)
        {
            for (var i = 0; i < _dots.Count; i++)
            {
                var current = i == index;
                _dots[i].Opacity = current ? 0.95 : 0.4;
                _dots[i].Width = current ? DotWidth * 2.5 : DotWidth;
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetItemStatus(
                    _dots[i], current ? Localization.T("hero.current") : "");
            }
        }

        _index = index;
        if (!Motion.Enabled) return;
        _timer.Stop();
        _timer.Start();
    }

    private FrameworkElement Slide(AppRow row)
    {
        var root = new Grid();

        var gradient = new LinearGradientBrush
        {
            StartPoint = new Windows.Foundation.Point(0, 0),
            EndPoint = new Windows.Foundation.Point(1, 0.6)
        };
        gradient.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(255, 0xB8, 0x4A, 0x1B), Offset = 0 });
        gradient.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(255, 0xD8, 0x62, 0x2A), Offset = 0.5 });
        gradient.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(255, 0xE8, 0x8B, 0x4E), Offset = 1 });

        // The slide wears the app's own hero picture when the catalog names one - the same
        // picture the wide card draws, through the same cache, so it survives being offline.
        // The Hub's amber block stays underneath as the fallback: a machine that has not fetched
        // the picture yet, or a catalog entry without one, gets the block rather than a hole.
        // What is never drawn is a screenshot of another window, which under this app's name
        // reads as a broken page.
        var backdrop = new Border { CornerRadius = new CornerRadius(Tokens.RadiusCard), Background = gradient };
        root.Children.Add(backdrop);
        if (!string.IsNullOrWhiteSpace(row.HeroCardUrl))
        {
            CardPicture.Fill(backdrop, row, wide: true);
        }

        // Darkens the side the text sits on so the words stay readable on any picture. Over the
        // hero art it has to carry more weight than over the flat block, because the picture is
        // bright exactly where the title lands.
        var picture = !string.IsNullOrWhiteSpace(row.HeroCardUrl);
        var shade = new LinearGradientBrush
        {
            StartPoint = new Windows.Foundation.Point(0, 0.5),
            EndPoint = new Windows.Foundation.Point(1, 0.5)
        };
        shade.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(picture ? (byte)215 : (byte)70, 0, 0, 0), Offset = 0 });
        shade.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(picture ? (byte)175 : (byte)0, 0, 0, 0), Offset = 0.35 });
        shade.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(picture ? (byte)85 : (byte)0, 0, 0, 0), Offset = 0.58 });
        shade.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(0, 0, 0, 0), Offset = 0.78 });
        shade.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(0, 0, 0, 0), Offset = 1 });
        root.Children.Add(new Border { CornerRadius = new CornerRadius(Tokens.RadiusCard), Background = shade });

        var content = new Grid { Padding = Tokens.InsetXxl, ColumnSpacing = Tokens.SpaceXl, Margin = new Thickness(48, 0, 48, 0) };
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var icon = new Border
        {
            Width = 72,
            Height = 72,
            CornerRadius = new CornerRadius(16),
            VerticalAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(60, 255, 255, 255))
        };
        AppIcons.Fill(icon, row);
        content.Children.Add(icon);

        var text = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Spacing = Tokens.SpaceS,
            // Over a picture the words take the side the art leaves empty, and the measure is
            // narrower so the sentence stops before the art's own subject instead of crossing it.
            HorizontalAlignment = picture ? HorizontalAlignment.Left : HorizontalAlignment.Stretch,
            MaxWidth = picture ? 420 : 560
        };
        text.Children.Add(new TextBlock
        {
            Text = row.Title,
            FontSize = Tokens.TypeHeadlineSize,
            FontWeight = Tokens.TypeHeadlineFontWeight,
            Foreground = new SolidColorBrush(Microsoft.UI.Colors.White),
            TextWrapping = TextWrapping.Wrap
        });
        // The wide card has the room the square one does not, so it shows the whole sentence.
        var line = string.IsNullOrWhiteSpace(row.DescriptionLong) ? row.Description : row.DescriptionLong;
        if (!string.IsNullOrWhiteSpace(line))
        {
            text.Children.Add(new TextBlock
            {
                Text = line,
                FontSize = Tokens.TypeBodySize,
                Foreground = new SolidColorBrush(Microsoft.UI.Colors.White),
                Opacity = 0.93,
                TextWrapping = TextWrapping.Wrap,
                MaxLines = 3
            });
        }

        var action = new Button
        {
            Background = new SolidColorBrush(Microsoft.UI.Colors.White),
            BorderThickness = new Thickness(0),
            Margin = Tokens.MarginTopS,
            Padding = Tokens.ButtonPadding,
            HorizontalAlignment = HorizontalAlignment.Left,
            // The same glyph the card wears, with the word after it: the symbol is the constant
            // everywhere, and the word is the hero's privilege because it is the one place on
            // the page with room for it. Drawn from the card's own path, so the stroke weight is
            // the same on both.
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Children =
                {
                    AppCard.ActionGlyphPath(row, 16, Windows.UI.Color.FromArgb(255, 0xA8, 0x40, 0x1A)),
                    new TextBlock
                    {
                        Text = AppCard.ActionLabel(row),
                        FontSize = Tokens.TypeBodySize,
                        FontWeight = Tokens.TypeTitleFontWeight,
                        Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0xA8, 0x40, 0x1A))
                    }
                }
            }
        };
        action.Click += (_, _) => AppCard.RunPrimary(row, _open);
        text.Children.Add(action);

        Grid.SetColumn(text, 1);
        content.Children.Add(text);
        root.Children.Add(content);

        root.Tapped += (_, _) => _open(row);
        return root;
    }
}

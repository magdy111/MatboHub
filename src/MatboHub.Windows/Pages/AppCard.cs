using System;
using System.Linq;
using Matbo.Design;
using MatboHub.Models;
using MatboHub.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Microsoft.UI.Text;

namespace MatboHub.Pages;

/// <summary>
/// One app, drawn as a card. Built in code rather than a template so the two pages that
/// show cards look identical without carrying two copies of the same XAML.
/// </summary>
internal static class AppCard
{
    /// <summary>
    /// The card is a button that also says "this is clickable" with the pointer itself. The
    /// cursor is protected on the base class, so it is set in this one line of subclass rather
    /// than left to the arrow he would otherwise see over something he can press.
    /// </summary>
    private sealed class HandButton : Button
    {
        public HandButton()
        {
            ProtectedCursor = Microsoft.UI.Input.InputSystemCursor.Create(
                Microsoft.UI.Input.InputSystemCursorShape.Hand);
        }
    }

    /// <summary>What fills a card's field, when the card is drawn with art at all.</summary>
    public enum CardArt
    {
        /// <summary>The neutral field on its own.</summary>
        None,

        /// <summary>The app's icon, large, softened and dimmed: the card reads as a poster.</summary>
        Soft,

        /// <summary>The app's icon, large and sharp, over a stronger band scrim.</summary>
        Sharp,

        /// <summary>
        /// The app's icon larger than the card, bled past the right edge and clipped to the
        /// card's own corner, so the picture is the card rather than a plate inside it.
        /// </summary>
        Bleed,

        /// <summary>
        /// A composition built in the app's own colour: rings, dots or bands, with a glow. The
        /// picture is made for the card, and none of it is the icon.
        /// </summary>
        Poster,

        /// <summary>
        /// The store's "Today" shape: artwork filling the card edge to edge, a small all-caps
        /// kicker, a large title and one line under it, with the band kept underneath.
        /// </summary>
        Today,

        /// <summary>
        /// The store's row shape: artwork filling the card edge to edge with the band on top of
        /// it, and nothing written on the art. The words live in the section header above the
        /// row, so a row of these stays quiet and the header does the talking.
        /// </summary>
        Art
    }

    // The drawn glyph a card wears before its icon arrives, and for good when there is none. The
    // glyph still differs from app to app so an icon-less card is not mistaken for another one;
    // the tile it sits on is neutral, like the card.
    private static readonly string[] FallbackGlyphs = { "\uE7B8", "\uE8B7", "\uE8D6" };

    /// <summary>
    /// The card's two shapes. The square one is what every row under the first wears: a 4:3
    /// rectangle, fixed, so no two cards in a row can disagree about their height. The wide one
    /// is the first row's own treatment and is deliberately a different shape.
    /// </summary>
    public const double SquareWidth = 300;
    public const double SquareHeight = 225;
    public const double WideWidth = 640;
    public const double WideHeight = 200;

    /// <summary>The band at the bottom of a card: a fixed height, the same on every card.</summary>
    private const double BandHeight = 74;

    public static FrameworkElement Build(AppRow row, Action<AppRow> open, bool wide = false, Brush? groundBrush = null, CardArt artStyle = CardArt.None, PosterStyle poster = PosterStyle.Rings)
    {
        // A Button, so the card is reachable with the keyboard: it takes focus, Enter and Space
        // open the app, and the focus ring is drawn here instead of the dotted default.
        // The shelf: the tile is a field taken from the app's own icon, the same field the Home
        // card wears, so one app looks like one app wherever it appears. An icon with no colour
        // in it keeps the neutral field and the hairline edge instead of a made-up tint.
        var neutralEdge = new SolidColorBrush(Palette.CardEdge);

        var border = new HandButton
        {
            CornerRadius = new CornerRadius(Tokens.RadiusCard),
            BorderThickness = new Thickness(1),
            Padding = Tokens.CardPadding,
            Background = HomeSections.TileGradient(),
            BorderBrush = neutralEdge,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            // Without this the art collapses to the band's own height and sits centred, which
            // draws the band as a strip through the middle with art above and below it.
            VerticalContentAlignment = VerticalAlignment.Stretch,
            UseSystemFocusVisuals = false
        };

        // The shape is fixed here, not left to the picture inside: a card is 4:3 in the rows
        // under the first, and the first row's card is wide on purpose.
        // The card carries its app's id, so the capture pass can press a real card and photograph
        // the card becoming the page instead of guessing where one is.
        border.Tag = row.Id;
        border.Width = wide ? WideWidth : SquareWidth;
        border.Height = wide ? WideHeight : SquareHeight;
        border.Padding = new Thickness(0);
        border.CornerRadius = new CornerRadius(Tokens.RadiusCard);

        var grid = new Grid { ColumnSpacing = Tokens.SpaceM };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var icon = Icon(row);
        Grid.SetColumn(icon, 0);
        grid.Children.Add(icon);

        // The words inside the band are sized from the card's own width, and they stay on one
        // line each: a name that wraps and a state line that runs past the card's edge are both
        // worse than a name that ends in an ellipsis. Nothing in a card is cut off by its edge.
        var nameSize = wide ? 22.0 : 16.0;
        var lineSize = wide ? 13.0 : 12.0;

        var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock
        {
            // The name, never nothing: a row whose title has not arrived yet wears its id,
            // because a card with a picture and no name is not a card a person can read.
            Text = string.IsNullOrWhiteSpace(row.Title) ? row.Id : row.Title,
            FontSize = nameSize,
            FontWeight = Tokens.TypeTitleFontWeight,
            TextWrapping = TextWrapping.NoWrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 1,
            // The band sits on the card's own art, which is dark whatever the page is wearing,
            // so its ink is the light one in both themes: a name in the page's text colour is
            // unreadable on a picture in the light palette.
            Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0xF2, 0xF0, 0xED))
        });
        text.Children.Add(new TextBlock
        {
            // On a Today card the one-line description is already on the art, so the band
            // carries the state instead of saying the same words twice.
            Text = artStyle == CardArt.Today || string.IsNullOrWhiteSpace(row.Description)
                ? StateLine(row)
                : row.Description,
            FontSize = lineSize,
            Opacity = 0.72,
            TextWrapping = TextWrapping.NoWrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 1,
            Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0xD8, 0xD4, 0xCE))
        });
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        var install = new CardInstall(row);

        // The action's disc, when there is an action. Declared here so the focus handlers below
        // can put the ring on it, because the ring belongs to the control and not to the card.
        Border? disc = null;

        // A button only exists when there is something behind it: a build to install, or an
        // app that is on the machine and can be opened. A placeholder entry gets no button.
        if (row.CanInstall || !string.IsNullOrEmpty(row.InstalledVersion))
        {
            // The action is one icon, and that one icon has three faces: a download when the
            // app is not here, a pair of circular arrows when a newer version is waiting, and a
            // window with an arrow leaving it when it is installed and current. Same size and
            // same place in all three, so the card never shifts and he never has to look for the
            // button again. The faces are told apart by shape alone: every disc is the same flat
            // white, and nothing here waits on a hover.
            var label = ActionLabel(row);

            // The three faces are drawn, not typed: a font glyph cannot be made heavier, and the
            // line inside the disc has to be thick enough to read at 34 points and stay crisp at
            // 200 percent. Vector paths take a stroke weight and scale with the display.
            var glyph = ActionGlyphPath(row, wide ? 20 : 17, Palette.ButtonInk);

            // The disc: flat white with the glyph cut into it in dark ink, the same family as the
            // white pill it replaced, only round and small. One disc for all three faces: the
            // same material, the same white, no tint on any of them, because the face is carried
            // by its glyph and the disc is only the plate the glyph sits on.
            disc = new Border
            {
                CornerRadius = new CornerRadius(wide ? 19 : 17),
                BorderThickness = new Thickness(2),
                BorderBrush = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                Background = new SolidColorBrush(Palette.ButtonFace),
                Child = glyph,
                Width = wide ? 38 : 34,
                Height = wide ? 38 : 34
            };

            var button = new Button
            {
                Content = disc,
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(5),
                MinWidth = 44,
                MinHeight = 44,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };

            // The control answers the pointer the same way the card does: it dims on press and
            // comes back on release, so the disc is part of the card rather than a sticker on it.
            button.PointerPressed += (_, _) => disc.Opacity = 0.82;
            button.PointerReleased += (_, _) => disc.Opacity = 1;
            button.PointerExited += (_, _) => disc.Opacity = 1;

            // What the face means, in words, for anyone who needs the label: the tooltip and the
            // automation name both say install, update or open rather than showing a bare glyph.
            ToolTipService.SetToolTip(button, label);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, label);

            // The frame is there to be pressed, not to be seen. Without this the shell's own
            // button states paint a grey box of their own around the glyph under the pointer.
            foreach (var state in new[]
                     {
                         "ButtonBackgroundPointerOver", "ButtonBackgroundPressed",
                         "ButtonBorderBrushPointerOver", "ButtonBorderBrushPressed"
                     })
            {
                button.Resources[state] = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            }

            button.Click += (_, _) => RunPrimary(row, open);

            Grid.SetColumn(button, 2);
            grid.Children.Add(button);

            // A transfer for this app is already running - started here, on the app page, or by
            // the Hub itself - so the card wears the progress instead of the button.
            if (CardInstall.IsComingDown(row.Id))
            {
                button.Visibility = Visibility.Collapsed;
                install.Show();
            }
        }

        // The card is art first: a ground drawn at the card's own size from the app's own
        // colours, then a band of fixed height at the bottom that carries the icon, the name
        // and the action. The band is a constant - same height, same gradient, same place on
        // every card - so the words never depend on what the art happens to be doing.
        var art = new Grid();

        // The ground is neutral on every card. Each app already brings its own design in its icon
        // and its art, and a tint taken from the app made the colour look like the design itself.
        // One neutral field means the icon, the name and the art are what tell one app from
        // another, and the hero stays the one place on the page where colour belongs.
        var ground = new Border
        {
            CornerRadius = new CornerRadius(Tokens.RadiusCard),
            Background = groundBrush ?? HomeSections.TileGradient()
        };
        art.Children.Add(ground);

        // The card is an advert for the app, and the only picture we have of an app is its icon.
        // So the icon is drawn large in the field: softened and dimmed when the card wants a
        // poster, sharp when it wants the mark itself. The field underneath stays neutral; the
        // colour in the card is the app's own icon and nothing else.
        if (artStyle == CardArt.Poster)
        {
            // The poster is composed from the app's own colour: shapes drawn in code, nothing
            // sourced, and nothing that is the icon itself.
            var posterHost = new Border { CornerRadius = new CornerRadius(Tokens.RadiusCard) };
            art.Children.Add(posterHost);
            PosterArt.Fill(posterHost, row, poster);
        }
        else if (artStyle is CardArt.Today or CardArt.Art)
        {
            // The picture is the card: a field washed in the app's own colour, the mark large in
            // its light, and the words sitting on the lower part of the art over a scrim.
            var todayHost = new Border { CornerRadius = new CornerRadius(Tokens.RadiusCard) };
            art.Children.Add(todayHost);
            CardPicture.Fill(todayHost, row, wide);

            // The wide card carries its words on the art. A card in a row does not: its words
            // are in the header above the row, and the card is the picture plus the strip.
            if (artStyle == CardArt.Today)
            {
                art.Children.Add(TodayWords(row, wide));
            }
        }
        else if (artStyle != CardArt.None && !string.IsNullOrWhiteSpace(row.IconUrl) &&
            Uri.TryCreate(row.IconUrl, UriKind.Absolute, out var iconUri))
        {
            var soft = artStyle == CardArt.Soft;
            var bleed = artStyle == CardArt.Bleed;

            // A bled icon is bigger than the card and hangs past its right edge, so what reaches
            // the edge is the icon's own picture and never the frame drawn around it.
            var size = bleed ? SquareHeight * 1.75 : SquareWidth * 0.66;

            var picture = new Image
            {
                // A soft one is decoded tiny and drawn large: the picture is resampled down and
                // back up, which is a blur without pulling an effect library into the app.
                Source = new BitmapImage { UriSource = iconUri, DecodePixelWidth = soft ? 16 : 256 },
                Width = size,
                Height = size,
                Stretch = Stretch.UniformToFill,
                Opacity = soft ? 0.42 : 0.92,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = bleed ? new Thickness(0, 0, -size * 0.42, 0) : new Thickness(0, 10, 26, 0),
                IsHitTestVisible = false
            };

            if (bleed)
            {
                // Clipped to the card's own corner, so nothing of the picture spills outside it.
                art.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(Tokens.RadiusCard),
                    Child = picture,
                    IsHitTestVisible = false
                });
            }
            else
            {
                art.Children.Add(picture);
            }
        }

        // Under the pointer the art lifts very slightly in brightness, so the whole card answers
        // rather than only its border. It is an overlay, so nothing about the card's box moves.
        var glow = new Border
        {
            CornerRadius = new CornerRadius(Tokens.RadiusCard),
            Background = new SolidColorBrush(Palette.ButtonFace),
            Opacity = 0,
            IsHitTestVisible = false
        };
        art.Children.Add(glow);

        var band = new Grid { Height = BandHeight, VerticalAlignment = VerticalAlignment.Bottom, Padding = new Thickness(14, 0, 14, 0) };
        band.Background = artStyle is CardArt.Sharp or CardArt.Bleed ? BandScrim(strong: true) : BandScrim();
        band.Children.Add(grid);

        art.Children.Add(band);

        // The transfer strip, when this app is coming down, sits over the band rather than
        // pushing the card taller: the card's shape is fixed.
        install.Panel.VerticalAlignment = VerticalAlignment.Bottom;
        art.Children.Add(install.Panel);

        border.Content = art;
        // A press on the card's own button is not a press on the card: the button installs,
        // or cancels, and the app page stays shut.
        border.Click += (_, args) =>
        {
            if (CameFromButton(args.OriginalSource, border)) return;
            // The card is the thing that becomes the page: it is handed over here, before the
            // page is built, and the page's own hero picks it up.
            Motion.MorphToPage(border);
            open(row);
        };

        // The lift under the pointer and the give on press, the same movement the Store uses,
        // a touch stronger than the other surfaces so the whole card answers. Nothing waits on
        // it: the click opens the app first.
        Motion.Lift(border, 1.08, 4, Motion.Fast, above: true);
        // When the window changes width the rows reflow: a card travels to its new place and
        // grows or shrinks into its new size rather than jumping there.
        Motion.Glide(border);

        // The three states, all of them short and none of them moving the card's own box: hover
        // lifts the card (the transform above) and brightens the art a little, press pushes it
        // back down, and focus brightens the art too so the ring and the surface agree.
        border.PointerEntered += (_, _) => Motion.Fade(glow, 0.07, Motion.Fast);
        border.PointerExited += (_, _) => Motion.Fade(glow, 0, Motion.Fast);

        // Focus is deliberate: a two-pixel accent edge, not the dotted outline, and it goes back
        // to the card's own edge when focus leaves.
        // The ring goes around the disc, not around the card: the control and the ring are the
        // same object, and the card's own edge stays as it was so nothing moves when focus lands.
        border.GotFocus += (_, _) =>
        {
            if (disc is not null) disc.BorderBrush = Accent();
            Motion.Fade(glow, 0.05, Motion.Fast);
        };
        border.LostFocus += (_, _) =>
        {
            if (disc is not null) disc.BorderBrush = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            Motion.Fade(glow, 0, Motion.Fast);
        };

        return border;
    }

    /// <summary>
    /// The three lines a Today card carries on its art: a small all-caps kicker, a large title
    /// and one line under it. All three are the app's own words, kept in both languages, and
    /// each one is optional: an app with no copy for the card falls back to its own name.
    /// </summary>
    private static FrameworkElement TodayWords(AppRow row, bool wide)
    {
        var stack = new StackPanel
        {
            Spacing = 3,
            Margin = new Thickness(wide ? 24 : 16, 0, wide ? 24 : 16, BandHeight + 8),
            VerticalAlignment = VerticalAlignment.Bottom,
            HorizontalAlignment = HorizontalAlignment.Left,
            MaxWidth = wide ? 360 : 268,
            IsHitTestVisible = false
        };

        var eyebrow = CardWord(row, "eyebrow");
        if (!string.IsNullOrWhiteSpace(eyebrow))
        {
            stack.Children.Add(new TextBlock
            {
                Text = eyebrow.ToUpperInvariant(),
                FontSize = wide ? 10.5 : 9.5,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                CharacterSpacing = 140,
                TextWrapping = TextWrapping.NoWrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxLines = 1,
                Opacity = 0.86,
                Foreground = new SolidColorBrush(Palette.ButtonFace)
            });
        }

        var title = CardWord(row, "title");
        stack.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(title) ? row.Title : title,
            FontSize = wide ? 27 : 19,
            FontWeight = Tokens.TypeTitleFontWeight,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 1,
            LineHeight = wide ? 32 : 23,
            Foreground = new SolidColorBrush(Palette.ButtonFace)
        });

        var sub = CardWord(row, "sub");
        if (!string.IsNullOrWhiteSpace(sub))
        {
            stack.Children.Add(new TextBlock
            {
                Text = sub,
                FontSize = wide ? 12.5 : 11.5,
                Opacity = 0.8,
                TextWrapping = TextWrapping.NoWrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxLines = 1,
                Foreground = new SolidColorBrush(Palette.ButtonFace)
            });
        }

        return stack;
    }

    /// <summary>One of a card's own words, or an empty string when the app has none.</summary>
    private static string CardWord(AppRow row, string part)
    {
        var key = $"card.{part}.{row.Id}";
        var value = Localization.T(key);
        if (!string.Equals(value, key, StringComparison.Ordinal))
        {
            return value;
        }

        // The Hub answers to more than one id across the catalog, so its copy is found either way.
        if (row.Id.StartsWith("matbo", StringComparison.OrdinalIgnoreCase))
        {
            var hubKey = $"card.{part}.matbo-hub";
            var hubValue = Localization.T(hubKey);
            if (!string.Equals(hubValue, hubKey, StringComparison.Ordinal))
            {
                return hubValue;
            }
        }

        return string.Empty;
    }

    /// <summary>
    /// Whether the click started on a button inside the card. A card is itself a button, so its
    /// own controls have to be recognised before the card treats the press as "open the app".
    /// </summary>
    private static bool CameFromButton(object? source, DependencyObject stopAt)
    {
        var node = source as DependencyObject;
        while (node is not null && !ReferenceEquals(node, stopAt))
        {
            if (node is Button) return true;
            node = VisualTreeHelper.GetParent(node);
        }

        return false;
    }

    /// <summary>
    /// Pressing Install on a card or a tile: the download and the install run from here, and the
    /// card turns into the progress strip while they do. When there is nothing to install from
    /// - no release the Hub can read - the app's page is where the reason is, so the press goes
    /// there instead of doing nothing.
    /// </summary>
    /// <summary>
    /// The one action a card's button performs, on every surface that draws it: open the app when
    /// it is here and current, install or update when there is a build to take, and the app's page
    /// when there is nothing on this machine to open. A button that says Open has to open.
    /// </summary>
    public static void RunPrimary(AppRow row, Action<AppRow> open)
    {
        if (!row.HasUpdate && !string.IsNullOrEmpty(row.InstalledVersion))
        {
            if (InstallService.OpenInstalled(row.Id, out var openError))
            {
                return;
            }

            Log.Warn($"Card: {row.Id} is listed as installed but nothing opened ({openError}); showing its page");
            open(row);
            return;
        }

        var entry = AppRegistry.All.FirstOrDefault(e => string.Equals(e.Id, row.Id, StringComparison.OrdinalIgnoreCase));
        var release = entry is null ? null : ReleasesClient.CachedFor(entry, App.Updates.Channel)?.Release;
        var asset = entry is null || release is null ? null : release.AppAsset(entry.Id);

        if (entry is null || release is null || asset is null)
        {
            Log.Info($"Card: nothing to install for {row.Id}, opening its page instead");
            open(row);
            return;
        }

        Log.Info($"Card: installing {entry.Id} {release.Version} from the card");
        _ = InstallFlow.RunAsync(entry, release, asset);

        // The card is redrawn from the transfer's own state, so it shows the strip from the
        // first frame instead of waiting for the next progress tick.
        App.Main?.DispatcherQueue?.TryEnqueue(ShellState.RaiseChanged);
    }

    /// <summary>
    /// The panel surface, so a plain panel can sit next to a card and look the same. It is the
    /// neutral the shelf uses, not a theme lookup: the shell is pinned dark, and a looked-up
    /// card brush came back light on a dark page, which left white text on a pale panel.
    /// </summary>
    public static Brush Background() => new SolidColorBrush(Palette.Card);

    /// <summary>The panel edge, matching <see cref="Background"/>.</summary>
    public static Brush Stroke() => new SolidColorBrush(Palette.CardEdge);

    /// <summary>
    /// The face of the action, drawn as a path in a 24 unit box so its stroke can be set rather
    /// than inherited. Dark ink on the white disc, round caps and joins, and the same weight on
    /// all three faces so they read as one family.
    /// </summary>
    public static FrameworkElement ActionGlyphPath(AppRow row, double size, Windows.UI.Color ink)
    {
        var path = new Microsoft.UI.Xaml.Shapes.Path
        {
            Width = 24,
            Height = 24,
            Stretch = Stretch.None,
            Stroke = new SolidColorBrush(ink),
            StrokeThickness = row.HasUpdate ? 2.0 : 2.6,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            Data = GlyphGeometry(row)
        };

        // A Canvas gives the geometry a fixed 24 unit box to be drawn in. Without a box the
        // stroke-only path measures to nothing and the disc comes out blank.
        var box = new Canvas { Width = 24, Height = 24 };
        box.Children.Add(path);

        return new Viewbox
        {
            Width = size,
            Height = size,
            Stretch = Stretch.Uniform,
            Child = box
        };
    }

    private static Geometry GlyphGeometry(AppRow row)
    {
        if (row.HasUpdate) return RefreshGlyph();
        if (string.IsNullOrEmpty(row.InstalledVersion)) return DownloadGlyph();
        return LaunchGlyph();
    }

    /// <summary>An arrow down onto a line: the app is not here and can be taken.</summary>
    private static Geometry DownloadGlyph()
    {
        var g = new PathGeometry();
        g.Figures.Add(Line(12, 3.4, 12, 15.4));
        g.Figures.Add(Polyline(6.8, 10.6, 12, 16, 17.2, 10.6));
        g.Figures.Add(Line(5, 20.4, 19, 20.4));
        return g;
    }

    /// <summary>A window with an arrow leaving it: the app is here and opens in its own window.</summary>
    private static Geometry LaunchGlyph()
    {
        var g = new PathGeometry();
        g.Figures.Add(Polyline(15.4, 9.2, 15.4, 19.6, 4.4, 19.6, 4.4, 8.6, 9.6, 8.6));
        g.Figures.Add(Line(10.6, 13.4, 19.4, 4.6));
        g.Figures.Add(Polyline(13.6, 4.6, 19.4, 4.6, 19.4, 10.4));
        return g;
    }

    /// <summary>Two arcs, each with its own head, going round: a newer version is waiting.</summary>
    private static Geometry RefreshGlyph()
    {
        var g = new PathGeometry();
        AddArc(g, 132);
        AddArc(g, -48);
        return g;
    }

    private static void AddArc(PathGeometry geometry, double startDegrees)
    {
        const double cx = 12, cy = 12, radius = 6.8, sweep = 128;
        var a0 = startDegrees * Math.PI / 180;
        var a1 = (startDegrees + sweep) * Math.PI / 180;

        var from = new Point(cx + radius * Math.Cos(a0), cy + radius * Math.Sin(a0));
        var to = new Point(cx + radius * Math.Cos(a1), cy + radius * Math.Sin(a1));

        var arc = new PathFigure { StartPoint = from, IsClosed = false, IsFilled = false };
        arc.Segments.Add(new ArcSegment
        {
            Point = to,
            Size = new Size(radius, radius),
            IsLargeArc = false,
            SweepDirection = SweepDirection.Clockwise
        });
        geometry.Figures.Add(arc);

        // The head sits on the end of the arc and turns back against the direction of travel, so
        // it points the way the arrow goes round.
        var tx = -Math.Sin(a1);
        var ty = Math.Cos(a1);
        const double head = 3.0;
        foreach (var turn in new[] { 2.6, -2.6 })
        {
            var hx = to.X - (tx * Math.Cos(turn) - ty * Math.Sin(turn)) * head;
            var hy = to.Y - (tx * Math.Sin(turn) + ty * Math.Cos(turn)) * head;
            geometry.Figures.Add(Line(hx, hy, to.X, to.Y));
        }
    }

    private static PathFigure Line(double x1, double y1, double x2, double y2)
    {
        var figure = new PathFigure { StartPoint = new Point(x1, y1), IsClosed = false, IsFilled = false };
        figure.Segments.Add(new LineSegment { Point = new Point(x2, y2) });
        return figure;
    }

    private static PathFigure Polyline(params double[] points)
    {
        var figure = new PathFigure
        {
            StartPoint = new Point(points[0], points[1]),
            IsClosed = false,
            IsFilled = false
        };

        for (var i = 2; i + 1 < points.Length; i += 2)
        {
            figure.Segments.Add(new LineSegment { Point = new Point(points[i], points[i + 1]) });
        }

        return figure;
    }

    /// <summary>
    /// The glyph the action wears, in all three states: a download when the app is not here, a
    /// pair of circular arrows when a newer version is waiting, a window with an arrow leaving it
    /// when it is installed and current. The card draws it alone and the hero draws it with the
    /// word, so it is one symbol. The shapes live in DownloadGlyph, RefreshGlyph and LaunchGlyph
    /// so the stroke weight is set once and the three faces stay one family.
    /// </summary>
    public static string ActionLabel(AppRow row)
    {
        if (row.HasUpdate) return Localization.T("action.update");
        if (!string.IsNullOrEmpty(row.InstalledVersion)) return Localization.T("action.open");
        return Localization.T("action.install");
    }

    public static string StateLine(AppRow row)
    {
        if (row.HasUpdate)
        {
            return $"{Localization.T("state.updateavailable")} · {row.InstalledVersion} → {row.AvailableVersion}";
        }

        if (!string.IsNullOrEmpty(row.InstalledVersion))
        {
            return $"{Localization.T("state.uptodate")} · {row.InstalledVersion}";
        }

        if (!string.IsNullOrEmpty(row.AvailableVersion))
        {
            return $"{Localization.T("state.notinstalled")} · {row.AvailableVersion}";
        }

        return Localization.T("state.notavailable");
    }

    private static FrameworkElement Icon(AppRow row)
    {
        var host = new Border
        {
            Width = 46,
            Height = 46,
            CornerRadius = new CornerRadius(Tokens.RadiusCard),
            Background = HomeSections.TileGradient(),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new FontIcon
            {
                Glyph = FallbackGlyphs[StableHash.Of(row.Id) % FallbackGlyphs.Length],
                FontSize = Tokens.IconM,
                Foreground = new SolidColorBrush(Microsoft.UI.Colors.White)
            }
        };

        // The drawn glyph stays until a real icon arrives, and stays for good if there is none.
        AppIcons.Fill(host, row);
        return host;
    }

    /// <summary>The accent edge the focus ring uses.</summary>
    private static Brush Accent() => Brush("AccentFillColorDefaultBrush", "AccentFillColorDefaultBrush");

    private static Brush Brush(string key, string fallbackKey)
    {
        if (Application.Current.Resources.TryGetValue(key, out var value) && value is Brush brush) return brush;
        if (Application.Current.Resources.TryGetValue(fallbackKey, out var other) && other is Brush fallback) return fallback;
        return new SolidColorBrush(Microsoft.UI.Colors.Transparent);
    }

    /// <summary>
    /// The band: a fixed-height scrim, darkest at its bottom edge, the same on every card. It is
    /// what makes the words legible by construction instead of by luck with the art.
    /// </summary>
    private static Brush BandScrim(bool strong = false)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Windows.Foundation.Point(0, 0),
            EndPoint = new Windows.Foundation.Point(0, 1)
        };
        // A card whose art reaches the band keeps a sharp picture behind the words, so the scrim
        // over it starts higher and goes darker: the words are still read against the band, not
        // against whatever the icon happens to be doing.
        brush.GradientStops.Add(new GradientStop
        {
            Color = Windows.UI.Color.FromArgb(strong ? (byte)90 : (byte)0, 6, 6, 8), Offset = 0
        });
        brush.GradientStops.Add(new GradientStop
        {
            Color = Windows.UI.Color.FromArgb(strong ? (byte)220 : (byte)190, 6, 6, 8), Offset = 0.45
        });
        brush.GradientStops.Add(new GradientStop
        {
            Color = Windows.UI.Color.FromArgb(strong ? (byte)248 : (byte)235, 6, 6, 8), Offset = 1
        });
        return brush;
    }

}

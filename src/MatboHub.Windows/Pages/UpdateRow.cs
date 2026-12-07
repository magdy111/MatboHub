using System;
using Matbo.Design;
using MatboHub.Models;
using MatboHub.Services;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace MatboHub.Pages;

/// <summary>
/// One line of the Updates and downloads list, laid out the way the Store's page is: the app's
/// icon, its name with the publisher under it, then its category, its size and when it landed on
/// this machine, then the one action that fits its state and a menu for the rest. Built here
/// rather than in a template so the row can carry its own menu and hide its columns when the
/// window is narrow, and so every row shares the Hub's motion.
/// </summary>
internal static class UpdateRow
{
    public static FrameworkElement Build(
        AppRow row,
        string publisher,
        string category,
        string modified,
        bool narrow,
        Action<AppRow> primary,
        Action<AppRow> moreInfo,
        Action<AppRow> check,
        Action<AppRow> releasePage)
    {
        var grid = new Grid { ColumnSpacing = Tokens.SpaceL, Padding = new Thickness(4, 10, 4, 10) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });   // icon
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); // name
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) }); // category
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });  // size
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(160) }); // modified
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });   // action
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });   // menu

        var icon = new Border
        {
            Width = 40,
            Height = 40,
            CornerRadius = new CornerRadius(Tokens.RadiusButton),
            VerticalAlignment = VerticalAlignment.Center
        };
        AppIcons.Fill(icon, row);
        grid.Children.Add(icon);

        var words = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(new TextBlock
        {
            Text = row.Title,
            FontSize = Tokens.TypeBodySize,
            FontWeight = Tokens.TypeTitleFontWeight,
            MaxLines = 1,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        if (!string.IsNullOrEmpty(publisher))
        {
            words.Children.Add(new TextBlock
            {
                Text = publisher,
                FontSize = Tokens.TypeCaptionSize,
                Opacity = 0.65,
                MaxLines = 1,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
        }
        Grid.SetColumn(words, 1);
        grid.Children.Add(words);

        if (!narrow)
        {
            grid.Children.Add(Cell(category, 2));
            grid.Children.Add(Cell(FormatSize(row.Size), 3));
            grid.Children.Add(Cell(modified, 4));
        }

        var action = new Button
        {
            Content = ActionLabel(row),
            MinWidth = 96,
            VerticalAlignment = VerticalAlignment.Center
        };
        // The same primary treatment as the hero and the tiles: white on the dark shell with
        // dark ink on it, so the one action that matters looks the same on every surface.
        if (row.HasUpdate || (row.CanInstall && string.IsNullOrEmpty(row.InstalledVersion)))
        {
            action.Background = new SolidColorBrush(Palette.ButtonFace);
            action.Foreground = new SolidColorBrush(Palette.ButtonInk);
            action.BorderBrush = new SolidColorBrush(Palette.ButtonFace);
        }

        var captured = row;
        action.Click += (_, _) => primary(captured);
        Grid.SetColumn(action, 5);
        grid.Children.Add(action);

        var menu = new Button
        {
            Content = new FontIcon { Glyph = "\uE712", FontSize = Tokens.IconXs },
            Padding = new Thickness(8, 2, 8, 2),
            VerticalAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0)),
            BorderThickness = new Thickness(0)
        };

        var flyout = new MenuFlyout();
        var info = new MenuFlyoutItem { Text = Localization.T("updates.action.moreinfo") };
        info.Click += (_, _) => moreInfo(captured);
        flyout.Items.Add(info);

        var again = new MenuFlyoutItem { Text = Localization.T("updates.action.checkone") };
        again.Click += (_, _) => check(captured);
        flyout.Items.Add(again);

        var release = new MenuFlyoutItem { Text = Localization.T("updates.action.release") };
        release.Click += (_, _) => releasePage(captured);
        flyout.Items.Add(release);

        menu.Flyout = flyout;
        ToolTipService.SetToolTip(menu, Localization.T("updates.menu"));
        Grid.SetColumn(menu, 6);
        grid.Children.Add(menu);

        var host = new Border
        {
            CornerRadius = new CornerRadius(Tokens.RadiusSmall),
            BorderThickness = new Thickness(0, 0, 0, 1),
            BorderBrush = AppCard.Stroke(),
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0)),
            Child = grid
        };

        host.Tapped += (_, e) =>
        {
            e.Handled = true;
            moreInfo(captured);
        };

        Motion.Lift(host, 1.004, 1);
        return host;
    }

    /// <summary>The one action that fits the row: update, open, install, or nothing to do here.</summary>
    private static string ActionLabel(AppRow row)
    {
        if (row.HasUpdate) return Localization.T("action.update");
        if (!string.IsNullOrEmpty(row.InstalledVersion)) return Localization.T("action.open");
        if (row.CanInstall) return Localization.T("action.install");
        return Localization.T("updates.action.moreinfo");
    }

    private static FrameworkElement Cell(string text, int column)
    {
        var block = new TextBlock
        {
            Text = text,
            FontSize = Tokens.TypeCaptionSize,
            Opacity = 0.72,
            VerticalAlignment = VerticalAlignment.Center,
            MaxLines = 1,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        Grid.SetColumn(block, column);
        return block;
    }

    public static string FormatSize(long bytes)
    {
        if (bytes <= 0) return "";
        string[] units = { "B", "KB", "MB", "GB" };
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return $"{value:0.#} {units[unit]}";
    }
}

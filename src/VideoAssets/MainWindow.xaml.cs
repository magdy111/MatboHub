using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using VideoAssets.Pages;
using VideoAssets.Services;
using Windows.Graphics;

namespace VideoAssets;

public sealed partial class MainWindow : Window
{
    private bool _started;
    private string _current = "scenes";

    public MainWindow()
    {
        InitializeComponent();
        Log.Info("MainWindow: XAML loaded");

        Workspace.Attach(DispatcherQueue);
        TrySetBackdrop();
        TryExtendTitleBar();
        Resize();

        Workspace.Changed += (_, _) => DispatcherQueue.TryEnqueue(() =>
        {
            RefreshTabs();
            RefreshStatus();
        });
        Workspace.StatusChanged += (_, _) => DispatcherQueue.TryEnqueue(() => RefreshStatus());

        Activated += OnFirstActivated;
        Closed += (_, _) =>
        {
            SaveSize();
            App.Shutdown();
        };

        Loc.Changed += (_, _) => DispatcherQueue.TryEnqueue(() => ApplyLanguage());
        ApplyLanguage(rebuildPage: false);
        Log.Info("MainWindow: ready");
    }

    /// <summary>
    /// Switches the whole window to the chosen language, live: the words, the reading direction
    /// (the rail moves to the other side with it) and the page on screen.
    /// </summary>
    private void ApplyLanguage(bool rebuildPage = true)
    {
        try
        {
            RootGrid.FlowDirection = Loc.Direction;
            Loc.Apply(RootGrid);

            SearchBox.PlaceholderText = Loc.T("Search this project");
            LangButton.Content = Loc.IsArabic ? "English" : "العربية";
            ScenesLabel.Text = Loc.T("Scenes");
            NotesLabel.Text = Loc.T("Notes");
            FavouritesLabel.Text = Loc.T("Favourites");
            UsedLabel.Text = Loc.T("Used");
            SettingsLabel.Text = Loc.T("Settings");
            ScenesNav.SetValue(Microsoft.UI.Xaml.Automation.AutomationProperties.NameProperty, Loc.T("Scenes"));
            NotesNav.SetValue(Microsoft.UI.Xaml.Automation.AutomationProperties.NameProperty, Loc.T("Notes"));
            FavouritesNav.SetValue(Microsoft.UI.Xaml.Automation.AutomationProperties.NameProperty, Loc.T("Favourites"));
            UsedNav.SetValue(Microsoft.UI.Xaml.Automation.AutomationProperties.NameProperty, Loc.T("Used"));
            SettingsNav.SetValue(Microsoft.UI.Xaml.Automation.AutomationProperties.NameProperty, Loc.T("Settings"));
            LangButton.SetValue(Microsoft.UI.Xaml.Automation.AutomationProperties.NameProperty, Loc.T("Language"));

            RefreshTabs();
            RefreshStatus();

            if (rebuildPage && ContentFrame.Content is FrameworkElement shown)
            {
                // The page on screen keeps its scene, its list and its scroll: its static words are
                // switched here and its own words are drawn again by Refresh.
                Loc.Apply(shown);
                (shown as IPageRefresh)?.Refresh();
            }

            Log.Info("MainWindow: language applied (" + (Loc.IsArabic ? "ar" : "en") + ")");
        }
        catch (Exception ex)
        {
            Log.Error("MainWindow: the language could not be applied", ex);
        }
    }

    private void Lang_Click(object sender, RoutedEventArgs e)
    {
        Log.Info("MainWindow: language button pressed");
        Loc.Toggle();
    }

    private void OnFirstActivated(object sender, WindowActivatedEventArgs args)
    {
        if (_started) return;
        _started = true;

        try
        {
            Navigate("scenes");
        }
        catch (Exception ex)
        {
            Log.Fatal("The first page could not be shown", ex);
        }
    }

    private void TrySetBackdrop()
    {
        try
        {
            if (MicaController.IsSupported())
            {
                SystemBackdrop = new MicaBackdrop { Kind = MicaKind.BaseAlt };
                Log.Info("Backdrop: Mica");
                return;
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Backdrop: Mica failed ({ex.Message})");
        }

        try
        {
            if (Application.Current.Resources.TryGetValue("ApplicationPageBackgroundThemeBrush", out var value)
                && value is Brush brush)
            {
                RootGrid.Background = brush;
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Backdrop: solid background failed ({ex.Message})");
        }
    }

    private void TryExtendTitleBar()
    {
        try
        {
            ExtendsContentIntoTitleBar = true;
            SetTitleBar(AppTitleBar);
        }
        catch (Exception ex)
        {
            Log.Warn($"Title bar: could not extend ({ex.Message})");
        }
    }

    private void Resize()
    {
        try
        {
            var width = Workspace.Settings.WindowWidth > 700 ? Workspace.Settings.WindowWidth : 1280;
            var height = Workspace.Settings.WindowHeight > 500 ? Workspace.Settings.WindowHeight : 800;
            AppWindow.Resize(new SizeInt32(width, height));
        }
        catch (Exception ex)
        {
            Log.Warn($"Window: could not size itself ({ex.Message})");
        }
    }

    private void SaveSize()
    {
        try
        {
            if (AppWindow.Presenter is OverlappedPresenter presenter
                && presenter.State == OverlappedPresenterState.Maximized)
            {
                return;
            }

            var size = AppWindow.Size;
            if (size.Width < 700 || size.Height < 500) return;

            Workspace.Settings.WindowWidth = size.Width;
            Workspace.Settings.WindowHeight = size.Height;
            Workspace.Save();
        }
        catch (Exception ex)
        {
            Log.Warn($"Window: the size could not be saved ({ex.Message})");
        }
    }

    // ---- the project tabs -------------------------------------------------------------

    private void RefreshTabs()
    {
        try
        {
            TabsHost.Children.Clear();

            foreach (var project in Workspace.Settings.Projects)
            {
                var open = project.Id == Workspace.CurrentId;
                var tab = new Button
                {
                    Content = project.Name,
                    Tag = project.Id,
                    Height = 28,
                    Padding = new Thickness(12, 0, 12, 0),
                    FontSize = 11.5,
                    CornerRadius = new CornerRadius(6),
                    Background = open
                        ? (Brush)Application.Current.Resources["CardBackgroundFillColorDefaultBrush"]
                        : new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                    BorderThickness = open ? new Thickness(1) : new Thickness(0)
                };

                if (open) tab.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
                tab.Click += (_, _) =>
                {
                    Log.Info($"MainWindow: tab {project.Name}");
                    Workspace.SwitchTo(project.Id);
                };
                Motion.Lift(tab, 1.01, 1);
                TabsHost.Children.Add(tab);
            }

            var add = new Button
            {
                Content = Loc.T("+  Add folder"),
                Height = 28,
                Padding = new Thickness(12, 0, 12, 0),
                FontSize = 11.5,
                CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                BorderThickness = new Thickness(1),
                BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"]
            };
            add.Click += AddFolder_Click;
            Motion.Lift(add, 1.01, 1);
            TabsHost.Children.Add(add);
        }
        catch (Exception ex)
        {
            Log.Error("MainWindow: the tabs could not be drawn", ex);
        }
    }

    private async void AddFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Log.Info("MainWindow: add folder pressed");
            var folder = await Pickers.FolderAsync(this);
            if (string.IsNullOrEmpty(folder)) { Log.Info("MainWindow: no folder chosen"); return; }

            Log.Info("MainWindow: folder chosen");
            await Workspace.AddFolderAsync(folder);
            Navigate("scenes");
        }
        catch (Exception ex)
        {
            Log.Error("MainWindow: the folder could not be added", ex);
        }
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        Workspace.SetSearch(SearchBox.Text);
    }

    private void RefreshStatus()
    {
        try
        {
            StatusText.Text = Workspace.Status;
        }
        catch (Exception)
        {
            // a status line is not worth an error
        }
    }

    // ---- the rail ---------------------------------------------------------------------

    private void Nav_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element && element.Tag is string tag)
        {
            Navigate(tag);
        }
    }

    /// <summary>A second launch asked for this window: shown, restored if minimized, in front.</summary>
    public void BringForward()
    {
        try
        {
            Log.Info("Window: bringing the window forward");
            AppWindow.Show();

            if (AppWindow.Presenter is OverlappedPresenter presenter &&
                presenter.State == OverlappedPresenterState.Minimized)
            {
                presenter.Restore();
            }

            Activate();
        }
        catch (Exception ex)
        {
            Log.Warn($"Window: could not be brought forward ({ex.Message})");
        }
    }

    public void ShowSettings() => Navigate("settings");

    /// <summary>Open a scene from another page.</summary>
    public void ShowScene(string scene)
    {
        Workspace.PendingScene = scene;
        Navigate("scenes");
        if (ContentFrame.Content is IPageRefresh page) page.Refresh();
    }

    private void Navigate(string tag)
    {
        Log.Info($"MainWindow: page {tag}");
        _current = tag;

        var page = tag switch
        {
            "notes" => typeof(NotesPage),
            "favourites" => typeof(MarksPage),
            "used" => typeof(MarksPage),
            "settings" => typeof(SettingsPage),
            _ => typeof(ScenesPage)
        };

        if (tag is "favourites" or "used")
        {
            App.MarkMode = tag == "used" ? MarksMode.Used : MarksMode.Favourites;
        }

        if (ContentFrame.CurrentSourcePageType != page)
        {
            ContentFrame.Navigate(page);
        }
        else
        {
            (ContentFrame.Content as Page)?.DispatcherQueue.TryEnqueue(() => (ContentFrame.Content as IPageRefresh)?.Refresh());
        }

        ContentFrame.BackStack.Clear();
        UpdateRail();
    }

    private void UpdateRail()
    {
        Paint(ScenesNav, ScenesIcon, ScenesLabel, _current == "scenes");
        Paint(NotesNav, NotesIcon, NotesLabel, _current == "notes");
        Paint(FavouritesNav, FavouritesIcon, FavouritesLabel, _current == "favourites");
        Paint(UsedNav, UsedIcon, UsedLabel, _current == "used");
        Paint(SettingsNav, SettingsIcon, SettingsLabel, _current == "settings");
    }

    private static void Paint(Button button, FontIcon icon, TextBlock label, bool active)
    {
        try
        {
            var accent = (Brush)Application.Current.Resources["AccentFillColorDefaultBrush"];
            var normal = (Brush)Application.Current.Resources["TextFillColorPrimaryBrush"];

            button.Background = active
                ? (Brush)Application.Current.Resources["CardBackgroundFillColorDefaultBrush"]
                : new SolidColorBrush(Microsoft.UI.Colors.Transparent);

            icon.Foreground = active ? accent : normal;
            label.Foreground = active ? accent : normal;
            label.FontWeight = active
                ? Microsoft.UI.Text.FontWeights.SemiBold
                : Microsoft.UI.Text.FontWeights.Normal;
        }
        catch (Exception)
        {
            // colours that cannot be found leave the rail as it was
        }
    }
}

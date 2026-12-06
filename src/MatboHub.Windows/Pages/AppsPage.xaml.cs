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
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _linger;

    public AppsPage()
    {
        InitializeComponent();

        // The whole page follows the language, not only its words.
        FlowDirection = Localization.Direction;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        TransferTrack.SizeChanged += (_, _) =>
        {
            if (TransferService.Current is { } state) PaintBar(state);
        };
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Localization.Apply(this);

        SourceBar.Title = Localization.T("updates.nosource");
        SourceBar.Message = Localization.T("updates.nosource.body");
        CheckBar.Title = Localization.T("updates.failed");
        OfflineBar.Title = Localization.T("updates.offline");
        OfflineBar.Message = Localization.T("updates.offline.body");

        App.Updates.StateChanged += OnUpdatesChanged;
        ShellState.Changed += OnStateChanged;
        TransferService.Changed += OnTransferChanged;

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

        Refresh();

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
        TransferService.Changed -= OnTransferChanged;
    }

    private bool _pointerInside;
    private bool _rebuildPending;

    private void OnStateChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(Build);

    private void OnUpdatesChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(() =>
    {
        Refresh();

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

        // The sentence about where updates come from belongs to the updates list, not to the
        // whole catalog, so it appears with the chip and goes with it.
        UpdatesLine.Visibility = _filter == Filter.Updates ? Visibility.Visible : Visibility.Collapsed;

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
                // The Updates chip has its own line: "nothing in the catalog" and "nothing to
                // update" are different answers, and the old page had the second one.
                Text = _filter == Filter.Updates ? Localization.T("updates.empty") : Localization.T("apps.nothing"),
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
            Body.Children.Add(BuiltEmpty());
        }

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
            var card = AppCard.Build(rows[i], OpenApp);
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

    // ---- What used to be the Updates page, now carried by this one -----------------------

    /// <summary>Puts the page on the Updates filter, for the rail and the capture.</summary>
    public void ShowUpdatesFilter()
    {
        _filter = Filter.Updates;
        AllChip.IsChecked = false;
        InstalledChip.IsChecked = false;
        UpdatesChip.IsChecked = true;
        Build();
    }

    /// <summary>Presses this page's own cancel, the way a click does. The capture uses it.</summary>
    public bool CapturePressCancel()
    {
        if (TransferService.Current is null) return false;
        TransferCancel_Click(this, new RoutedEventArgs());
        return true;
    }

    private void OnTransferChanged()
    {
        DispatcherQueue.TryEnqueue(ShowTransfer);
    }

    /// <summary>
    /// Whatever is in flight, wherever it was started from: a Hub update taking itself, an
    /// automatic update, or a download from an app page. Shown on this page so nobody has to
    /// guess why a build is slow to close or why the disk is busy.
    /// </summary>
    private void ShowTransfer()
    {
        var state = TransferService.Current;
        if (state is null)
        {
            TransferPanel.Visibility = Visibility.Collapsed;
            return;
        }

        TransferPanel.Visibility = Visibility.Visible;
        TransferTitle.Text = TransferWords.Title(state);
        TransferText.Text = TransferWords.Line(state);
        PaintBar(state);

        if (!state.Running)
        {
            // The outcome stays for a moment before the strip goes. A bar that disappears the
            // instant a download stops leaves a person unsure whether it stopped at all.
            TransferCancel.Visibility = Visibility.Collapsed;
            Linger();
            return;
        }

        StopLinger();
        TransferCancel.Visibility = state.Cancellable ? Visibility.Visible : Visibility.Collapsed;
        TransferCancel.IsEnabled = !state.CancelRequested;
        TransferCancel.Content = state.CancelRequested
            ? Localization.T("transfer.cancelling")
            : Localization.T("transfer.cancel");
    }

    /// <summary>
    /// The fill, measured against the track it sits in. A step that comes after the download -
    /// unpacking, installing - is a full track, because the file is in hand by then; a stopped
    /// transfer keeps the fill exactly where it stopped.
    /// </summary>
    private void PaintBar(TransferState state)
    {
        var width = TransferTrack.ActualWidth;
        if (width <= 0) return;

        var fraction = state.Stage is TransferStage.Downloading or TransferStage.Cancelled
            ? state.Fraction
            : 1;
        TransferFill.Width = Math.Round(width * Math.Clamp(fraction, 0, 1));
    }

    /// <summary>Forgets a finished transfer a few seconds after it finished.</summary>
    private void Linger()
    {
        if (_linger is not null) return;

        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromSeconds(6);
        timer.IsRepeating = false;
        timer.Tick += (_, _) =>
        {
            _linger = null;
            timer.Stop();
            TransferService.Clear();
        };

        _linger = timer;
        timer.Start();
    }

    private void StopLinger()
    {
        _linger?.Stop();
        _linger = null;
    }

    private void TransferCancel_Click(object sender, RoutedEventArgs e)
    {
        var state = TransferService.Current;
        if (state is null || !state.Cancellable || !TransferService.Cancel())
        {
            // Past the point where stopping is honest: say what can happen instead.
            TransferText.Text = Localization.T("transfer.toolate");
            return;
        }

        TransferCancel.IsEnabled = false;
        TransferCancel.Content = Localization.T("transfer.cancelling");
        TransferText.Text = Localization.T("transfer.cancelling");
    }

    /// <summary>
    /// The header's health: whether a check is running, what it found, when it last ran, which
    /// catalog is in hand, and the one bar that explains a check that could not finish.
    /// </summary>
    private void Refresh()
    {
        ShowTransfer();

        var state = App.Updates.State;
        StatusText.Text = state == Services.CheckState.Checking
            ? Localization.T("updates.checking")
            : Localization.IsArabic
                ? App.Updates.UpdateCount > 0
                    ? string.Format(Localization.T("updates.count"), App.Updates.UpdateCount)
                    : state switch
                    {
                        Services.CheckState.Failed => Localization.T("updates.failedline"),
                        Services.CheckState.NoSource => Localization.T("updates.nosourceline"),
                        _ => Localization.T("updates.noupdates")
                    }
                : App.Updates.StatusText;

        // Which catalog this is, said plainly: verified, official but unsigned, or his own
        // address with checksums only. It is never left for him to guess.
        var trust = App.Updates.TrustText;
        TrustText.Text = trust;
        TrustText.Visibility = string.IsNullOrEmpty(trust) ? Visibility.Collapsed : Visibility.Visible;

        var last = App.Updates.LastChecked;
        LastCheckedText.Text = last is null
            ? Localization.T("updates.never")
            : string.Format(Localization.T("updates.lastchecked"), last.Value.ToString("HH:mm:ss"));

        // Offline is not an error and never worded as one: it is the last good check, shown
        // with the time it happened, and it clears itself when a live answer comes back.
        var offline = App.Updates.IsOffline && state != Services.CheckState.Checking;
        OfflineBar.IsOpen = offline;

        if (offline)
        {
            SourceBar.IsOpen = false;
            CheckBar.IsOpen = false;

            var good = App.Updates.LastGoodCheck;
            OfflineBar.Title = good is null
                ? "Offline"
                : $"Offline, showing what was checked at {good.Value:HH:mm}";
            OfflineBar.Message = Localization.T("updates.cached.body");
        }
        else if (state == Services.CheckState.NoSource)
        {
            CheckBar.IsOpen = false;
            SourceBar.IsOpen = true;
            SourceBar.Severity = InfoBarSeverity.Warning;
            SourceBar.Title = Localization.T("updates.nothing");
            SourceBar.Message = Localization.T("updates.nothing.body");
            SourceAction.Visibility = Visibility.Collapsed;
        }
        else if (state == Services.CheckState.Failed)
        {
            // Never a dead end: what happened, when we last knew something, and when the
            // Hub tries again.
            SourceBar.IsOpen = false;
            CheckBar.IsOpen = true;
            CheckBar.Severity = InfoBarSeverity.Warning;

            var sentence = new System.Text.StringBuilder();
            if (last is not null)
            {
                sentence.Append($"Last checked at {last.Value:HH:mm}. ");
            }

            sentence.Append("Nothing is wrong with your install.");
            var next = App.Updates.NextCheckAt;
            if (next is not null)
            {
                sentence.Append($" Trying again at {next.Value:HH:mm}.");
            }

            CheckBar.Message = sentence.ToString();
        }
        else
        {
            SourceBar.IsOpen = false;
            CheckBar.IsOpen = false;
        }

        Busy.Visibility = state == Services.CheckState.Checking ? Visibility.Visible : Visibility.Collapsed;
        CheckButton.IsEnabled = state != Services.CheckState.Checking;
    }

    private async void CheckButton_Click(object sender, RoutedEventArgs e)
    {
        await App.Updates.CheckAsync(force: true);
    }

    private void OpenSettings_Click(object sender, RoutedEventArgs e)
    {
        App.Main?.ShowSettings();
    }

    private async void OpenReleasePage_Click(object sender, RoutedEventArgs e)
    {
        var repo = FirstRepo();
        if (string.IsNullOrEmpty(repo)) return;

        var url = Services.ReleasesClient.LatestPageUrl(repo);

        try
        {
            await Windows.System.Launcher.LaunchUriAsync(new Uri(url));
        }
        catch (Exception ex)
        {
            Services.Log.Warn($"Could not open {url}: {ex.Message}");
        }
    }

    private static string FirstRepo()
    {
        foreach (var entry in AppRegistry.All)
        {
            if (entry.HasRepo) return entry.Repo;
        }

        return "";
    }
}

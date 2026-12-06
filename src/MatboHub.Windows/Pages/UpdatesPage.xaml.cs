using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using MatboHub.Models;
using MatboHub.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MatboHub.Pages;

public sealed partial class UpdatesPage : Page
{
    private int _rowsShown;
    private bool _narrow;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _linger;

    public UpdatesPage()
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
        SizeChanged += (_, _) =>
        {
            var narrow = ActualWidth > 0 && ActualWidth < 900;
            if (narrow == _narrow) return;
            _narrow = narrow;
            FillRows();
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

        App.Updates.StateChanged += OnStateChanged;
        TransferService.Changed += OnTransferChanged;
        Refresh();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        App.Updates.StateChanged -= OnStateChanged;
        TransferService.Changed -= OnTransferChanged;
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

        // A transfer that stopped keeps the fill where it stopped, on the full track.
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

    /// <summary>
    /// Presses this page's own cancel, the way a click does. The capture uses it, and so does
    /// anyone whose click lands a moment after the step became one that cannot be stopped.
    /// </summary>
    public void CapturePressCancel()
    {
        TransferCancel_Click(this, new RoutedEventArgs());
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

    private void OnStateChanged(object? sender, EventArgs e)
    {
        DispatcherQueue.TryEnqueue(Refresh);
    }

    private void Refresh()
    {
        FillRows();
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
            // Hub tries again. No mention of rate limits, because the Hub no longer asks
            // the API anything.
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

        EmptyText.Visibility = _rowsShown == 0 ? Visibility.Visible : Visibility.Collapsed;
        Busy.Visibility = state == Services.CheckState.Checking ? Visibility.Visible : Visibility.Collapsed;
        CheckButton.IsEnabled = state != Services.CheckState.Checking;
    }

    private async void CheckButton_Click(object sender, RoutedEventArgs e)
    {
        await App.Updates.CheckAsync(force: true);
    }

    /// <summary>
    /// The list: one row per app, in the Store's columns. Rebuilt rather than patched, because
    /// every row's action, menu and columns follow the app's state.
    /// </summary>
    private void FillRows()
    {
        if (Rows is null) return;

        Rows.Children.Clear();
        _rowsShown = 0;

        var installed = InstalledStore.Load();

        foreach (var row in App.Updates.Rows)
        {
            if (string.IsNullOrEmpty(row.Id)) continue;

            var entry = AppRegistry.All.FirstOrDefault(e => string.Equals(e.Id, row.Id, StringComparison.OrdinalIgnoreCase));
            var publisher = Publisher(entry);
            var category = entry is null ? "" : Localization.Pick(entry.Category, entry.CategoryAr);

            var modified = "";
            if (installed.TryGetValue(row.Id, out var state) && state.InstalledAt is { } at)
            {
                modified = string.Format(Localization.T("updates.modified"), at.LocalDateTime.ToString("d"));
            }

            Rows.Children.Add(UpdateRow.Build(row, publisher, category, modified, _narrow,
                Primary, MoreInfo, CheckAll, ReleasePage));
            _rowsShown++;
        }

        if (EmptyText is not null)
        {
            EmptyText.Visibility = _rowsShown == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    /// <summary>The row's button: open the app when it is here and current, otherwise its page.</summary>
    private void Primary(AppRow row)
    {
        if (!row.HasUpdate && !string.IsNullOrEmpty(row.InstalledVersion))
        {
            var installed = InstalledStore.Load();
            if (installed.TryGetValue(row.Id, out var state) && !string.IsNullOrEmpty(state.Path) && File.Exists(state.Path))
            {
                try
                {
                    Process.Start(new ProcessStartInfo { FileName = state.Path, UseShellExecute = true });
                    return;
                }
                catch (Exception ex)
                {
                    Services.Log.Warn($"Updates: {row.Id} did not start ({ex.Message})");
                }
            }
        }

        MoreInfo(row);
    }

    private void MoreInfo(AppRow row)
    {
        if (!string.IsNullOrEmpty(row.Id)) Frame.Navigate(typeof(AppDetailPage), row.Id);
    }

    private async void CheckAll(AppRow row) => await App.Updates.CheckAsync(force: true);

    private async void ReleasePage(AppRow row)
    {
        var entry = AppRegistry.All.FirstOrDefault(e => string.Equals(e.Id, row.Id, StringComparison.OrdinalIgnoreCase));
        if (entry is null || !entry.HasRepo) return;

        var url = Services.ReleasesClient.LatestPageUrl(entry.Repo);
        try
        {
            await Windows.System.Launcher.LaunchUriAsync(new Uri(url));
        }
        catch (Exception ex)
        {
            Services.Log.Warn($"Could not open {url}: {ex.Message}");
        }
    }

    /// <summary>Who publishes the app: the account its repository lives under.</summary>
    private static string Publisher(RegistryEntry? entry)
    {
        if (entry is null || !entry.HasRepo) return "";
        var cut = entry.Repo.IndexOf('/');
        return cut > 0 ? entry.Repo.Substring(0, cut) : entry.Repo;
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

using System;
using System.Collections.Generic;
using Matbo.Design;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MatboHub.Models;
using MatboHub.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Windows.ApplicationModel.DataTransfer;

namespace MatboHub.Pages;

public sealed partial class AppDetailPage : Page
{
    private string _id = "";
    private RegistryEntry? _entry;
    private ReleaseInfo? _release;
    private bool _busy;
    private bool _startedHere;
    private bool _descOpen;
    private bool _notesOpen;
    private bool _featuresOpen;
    private int _factColumns;
    private bool _topActionPossible;

    public AppDetailPage()
    {
        InitializeComponent();

        // The whole page follows the language, not only its words: in Arabic the rail,
        // the hero, the columns and every row run right to left.
        FlowDirection = Localization.Direction;

        // The transfer belongs to the app, so the bar is drawn from its state: it is read again
        // whenever the page is shown and follows every change while it is, so leaving the page and
        // coming back finds the bar where the download is, and a page that is gone stops listening.
        Loaded += (_, _) =>
        {
            TransferService.Changed += OnTransferChanged;
            ShowTransfer();
        };
        Unloaded += (_, _) => TransferService.Changed -= OnTransferChanged;
        Loaded += (_, _) =>
        {
            // The card that was pressed is handed over by the frame; the page's hero is where it
            // lands, so the square becomes the rectangle in one move.
            Motion.MorphInto(HeroPanel);
            Localization.Apply(this);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(BackButton, Localization.T("detail.back.name"));
            // The share and screenshot buttons are icons alone, and their tooltips are set further
            // down, after the pass above has already run: named here, a screen reader says what
            // they do on the first load instead of saying nothing until the language is switched.
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(ShareButton, Localization.T("detail.share"));
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(ShotsNextButton, Localization.T("detail.shots.next"));
            Motion.Lift(InstallButton, 1.01, 1);
            Motion.Lift(CheckButton, 1.01, 1);
            Motion.Lift(OpenButton, 1.01, 1);
            Motion.Lift(ShareButton, 1.01, 1);
            Motion.Lift(TopActionButton, 1.01, 1);
            ToolTipService.SetToolTip(ShareButton, Localization.T("detail.share"));
            ToolTipService.SetToolTip(ShotsNextButton, Localization.T("detail.shots.next"));
            FillDiscover();
            SyncPrimary();
            Adapt();

            // The blocks come in one after another when the page opens, with the same timings as
            // everywhere else. Reduced motion leaves them all in place.
            if (Motion.Enabled)
            {
                var index = 0;
                foreach (var child in MainColumn.Children)
                {
                    if (child is FrameworkElement element) Motion.Reveal(element, index++);
                }
            }
        };
        SizeChanged += (_, _) => Adapt();
        ContentScroller.ViewChanged += (_, _) => UpdateTopBar();
    }

    /// <summary>
    /// The bar's one button mirrors the page's primary action, so the two can never say
    /// different things: install or update when there is a build to take, open when the app is
    /// on the machine, and nothing at all when neither is true.
    /// </summary>
    private void SyncPrimary()
    {
        var canInstall = InstallButton.Visibility == Visibility.Visible;
        var canOpen = OpenButton.IsEnabled;

        _topActionPossible = canInstall || canOpen;
        TopActionButton.IsEnabled = canInstall ? InstallButton.IsEnabled : canOpen;
        TopActionButton.Content = canInstall ? InstallButton.Content : Localization.T("action.open");
        UpdateTopBar();
    }

    /// <summary>
    /// The bar's action appears once the hero has scrolled away, the way the Store's header
    /// does, and disappears again at the top of the page where the hero's own button is.
    /// </summary>
    private void UpdateTopBar()
    {
        if (!_topActionPossible)
        {
            TopActionButton.Visibility = Visibility.Collapsed;
            return;
        }

        var past = HeroPanel.ActualHeight > 0 && ContentScroller.VerticalOffset > HeroPanel.ActualHeight - 56;
        TopActionButton.Visibility = past ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void TopAction_Click(object sender, RoutedEventArgs e)
    {
        if (InstallButton.Visibility == Visibility.Visible)
        {
            await InstallAsync();
            return;
        }

        OpenApp();
    }

    private bool _narrow;

    /// <summary>
    /// The same page at any width: below 900 px the side column drops under the main column and
    /// the hero's icon and buttons shrink, and the facts go from three across to two to one.
    /// Nothing is pushed past the edge at any size, and nothing is hidden.
    /// </summary>
    private void Adapt()
    {
        var width = ActualWidth;
        if (width <= 0) return;

        var narrow = width < 900;
        if (narrow != _narrow)
        {
            _narrow = narrow;

            if (narrow)
            {
                SideColumn.Width = new GridLength(0);
                Grid.SetRow(SideStack, 1);
                Grid.SetColumn(SideStack, 0);
                Grid.SetColumnSpan(SideStack, 2);
                SideStack.Margin = new Thickness(0, Tokens.SpaceL, 0, 0);
                IconHost.Width = 64;
                IconHost.Height = 64;
                InstallButton.MinWidth = 0;
            }
            else
            {
                SideColumn.Width = new GridLength(320);
                Grid.SetRow(SideStack, 0);
                Grid.SetColumn(SideStack, 1);
                Grid.SetColumnSpan(SideStack, 1);
                SideStack.Margin = new Thickness(0);
                IconHost.Width = 88;
                IconHost.Height = 88;
                InstallButton.MinWidth = 160;
            }
        }

        // The bar keeps its icon and its button at any width and gives up the name first.
        TopNameText.Visibility = width < 560 ? Visibility.Collapsed : Visibility.Visible;

        // The hero is shorter on a narrow window, where its words wrap onto more lines.
        HeroPanel.MinHeight = 0;   // hug what it holds: no reserved colour field

        var columns = width >= 1180 ? 3 : width >= 760 ? 2 : 1;
        if (columns != _factColumns)
        {
            _factColumns = columns;
            FillFacts();
            FillReqs();
        }
    }

    /// <summary>
    /// The hero's own colour, and nothing behind it.
    ///
    /// It used to paint the app's first screenshot there, edge to edge. A screenshot is a picture
    /// of the app's interface, so stretched behind the app's own name it read as a broken page:
    /// the numbers and the file names in it belonged to the app, not to the Hub, and no amount of
    /// scrim made them line up with anything. An app with no artwork of its own gets a designed
    /// block instead, which is what the Store does for the same case.
    /// </summary>
    private void PaintHero()
    {
        HeroPanel.MinHeight = 0;

        var brush = new LinearGradientBrush
        {
            StartPoint = new Windows.Foundation.Point(0, 0),
            EndPoint = new Windows.Foundation.Point(1, 1)
        };
        brush.GradientStops.Add(new GradientStop
        {
            Color = Palette.Accent,
            Offset = 0
        });
        brush.GradientStops.Add(new GradientStop
        {
            Color = Windows.UI.Color.FromArgb(255, 0x8E, 0x4A, 0x26),
            Offset = 0.6
        });
        brush.GradientStops.Add(new GradientStop
        {
            Color = Windows.UI.Color.FromArgb(255, 0x4A, 0x2A, 0x1C),
            Offset = 1
        });
        HeroPanel.Background = brush;
    }

    /// <summary>The app's own published icon in the big tile; the drawn glyph stays if there is none.</summary>
    private void ShowIcon(string? iconUrl)
    {
        if (_entry is null || string.IsNullOrWhiteSpace(iconUrl)) return;
        var row = new AppRow
        {
            Id = _entry.Id,
            Title = _entry.Name,
            IconUrl = iconUrl
        };

        AppIcons.Fill(IconHost, row);
        AppIcons.Fill(TopIcon, row);
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _id = e.Parameter as string ?? AppRegistry.All.FirstOrDefault()?.Id ?? "";
        App.LastDetailId = _id;
        _entry = AppRegistry.All.FirstOrDefault(x => x.Id == _id);
        PaintVersionBar();
        _ = LoadAsync();
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        if (Frame.CanGoBack)
        {
            Frame.GoBack();
            return;
        }

        App.Main?.ShowApps();
    }

    private async Task LoadAsync()
    {
        if (_entry is null)
        {
            SetStatus(InfoBarSeverity.Error, Localization.T("detail.unknown"), Localization.T("detail.unknown.body"));
            return;
        }

        NameText.Text = _entry.Name;
        TopNameText.Text = _entry.Name;
        // The page has room for the whole sentence; the card only has one line beside the
        // action, so the registry keeps the two strings apart and the short one is the card's.
        var about = string.IsNullOrWhiteSpace(_entry.DescriptionLong) ? _entry.Description : _entry.DescriptionLong;
        DescText.Text = about;
        DescText.FlowDirection = Prose.DirectionOf(about);
        ShortDescText.Text = _entry.Description;

        // The Store's Show more, on the description and on the changelog: both are long enough
        // to push everything else off the screen, and both open with one press.
        _descOpen = false;
        _notesOpen = false;
        DescText.MaxHeight = 96;
        NotesHost.MaxHeight = 260;
        DescToggle.Content = Localization.T("detail.showmore");
        NotesToggle.Content = Localization.T("detail.showmore");
        DescToggle.Visibility = about.Length > 220 ? Visibility.Visible : Visibility.Collapsed;

        FillFacts();
        FillReqs();
        FillFeatures();
        SubtitleText.Text = Subtitle();

        RefreshInstalled();

        if (!_entry.HasRepo)
        {
            InstallButton.IsEnabled = false;
            CheckButton.IsEnabled = false;
            SetStatus(InfoBarSeverity.Warning, Localization.T("detail.norepo"),
                Localization.T("detail.norepo.body"));
            return;
        }

        // What the saved catalog already says, painted before the network call so the page
        // opens with the version on it instead of three dashes. The check below replaces it.
        var saved = ReleasesClient.CachedFor(_entry, App.Updates.Channel);
        if (saved?.Release is { } known)
        {
            AvailableText.Text = known.Version + (known.Prerelease ? " (beta)" : "");

            var knownAsset = known.AppAsset(_entry.Id);
            SizeText.Text = knownAsset is null ? Localization.T("detail.nobuild") : BuildInfo.FormatSize(knownAsset.Size);
            PublishedText.Text = known.PublishedAt is null
                ? "-"
                : known.PublishedAt.Value.LocalDateTime.ToString("yyyy-MM-dd HH:mm");

            var knownNotes = Localization.Pick(known.Notes, known.NotesAr);
            var knownProse = string.IsNullOrWhiteSpace(knownNotes) ? Localization.T("detail.nonotes") : knownNotes;
            Prose.Fill(NotesHost, knownProse);
            FillShots(known.Screenshots);
            PaintHero();
            ShowIcon(known.IconUrl);
            NotesPanel.Visibility = Visibility.Visible;
            NotesToggle.Visibility = knownProse.Length > 400 ? Visibility.Visible : Visibility.Collapsed;
            FillFacts();
            SubtitleText.Text = Subtitle();
        }

        await CheckAsync();
    }

    private void RefreshInstalled()
    {
        var installed = InstalledStore.Load();
        installed.TryGetValue(_id, out var state);

        InstalledText.Text = state is null || string.IsNullOrEmpty(state.Version) ? Localization.T("state.notinstalled") : state.Version;

        var canOpen = state is not null && !string.IsNullOrEmpty(state.Path) && File.Exists(state.Path);
        OpenButton.IsEnabled = canOpen && !_busy;

        // Nothing installed, nothing to remove. The Hub itself is never offered.
        RemoveButton.Visibility = state is not null && !_busy &&
                                  !string.Equals(_id, "matbo-hub", StringComparison.OrdinalIgnoreCase)
            ? Visibility.Visible
            : Visibility.Collapsed;
        RollbackButton.IsEnabled = InstallService.CanRollback(_id) && !_busy;

        FillPanels();
        FillDiscover();
        SyncPrimary();
    }


    /// <summary>
    /// The panel installs for this app: one row for each editor that is on this machine, each
    /// with the button that puts the panel inside it. Pressing the button is the whole consent.
    /// The Windows prompt appears only where the plugin folder is machine-wide (Resolve), and
    /// everything after it is automatic.
    /// </summary>
    private void FillPanels()
    {
        PanelsList.Children.Clear();

        if (!string.Equals(_id, "video-assets", StringComparison.OrdinalIgnoreCase))
        {
            PanelsPanel.Visibility = Visibility.Collapsed;
            return;
        }

        if (PanelInstall.PremiereInstalled(out var premiereVersion))
        {
            PanelsList.Children.Add(PanelRow("premiere", PanelInstall.HostName, premiereVersion,
                PanelInstall.Installed, PanelInstall.State));
        }

        if (ResolvePanelInstall.ResolveInstalled(out var resolveVersion))
        {
            PanelsList.Children.Add(PanelRow("resolve", ResolvePanelInstall.HostName, resolveVersion,
                ResolvePanelInstall.Installed, ResolvePanelInstall.State));
        }

        PanelsPanel.Visibility = PanelsList.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private FrameworkElement PanelRow(string host, string title, string version, bool installed, string state)
    {
        var words = new StackPanel { Spacing = 2 };
        words.Children.Add(new TextBlock
        {
            Text = version.Length > 0 ? title + " " + version : title,
            Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"]
        });

        var status = new TextBlock
        {
            Text = PanelStateText(installed, state),
            Opacity = 0.7,
            TextWrapping = TextWrapping.Wrap,
            Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"]
        };
        words.Children.Add(status);

        var button = new Button
        {
            Content = installed ? Localization.T("panel.reinstall") : Localization.T("panel.install"),
            MinWidth = 150,
            VerticalAlignment = VerticalAlignment.Center
        };

        button.Click += async (sender, args) =>
        {
            button.IsEnabled = false;
            status.Text = Localization.T("panel.installing");

            var isPremiere = string.Equals(host, "premiere", StringComparison.OrdinalIgnoreCase);
            var result = isPremiere
                ? await PanelInstall.InstallAsync()
                : await ResolvePanelInstall.InstallAsync();

            Log.Info($"Panel button: {host} finished with '{result}'");

            if (result is "installed" or "repaired" or "pending-restart")
            {
                SetStatus(InfoBarSeverity.Success, Localization.T("panel.done"),
                    Localization.T(isPremiere ? "panel.nextsteps.premiere" : "panel.nextsteps.resolve"));
            }
            else if (result == "cancelled")
            {
                SetStatus(InfoBarSeverity.Informational, Localization.T("panel.cancelled"),
                    Localization.T("panel.cancelled.body"));
            }
            else
            {
                SetStatus(InfoBarSeverity.Warning, Localization.T("panel.failed"),
                    Localization.T("panel.failed.body"));
            }

            FillPanels();
        };

        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(words);
        Grid.SetColumn(button, 1);
        grid.Children.Add(button);

        return new Border
        {
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(14, 12, 14, 12),
            Background = BrushFrom("CardBackgroundFillColorDefaultBrush"),
            BorderBrush = BrushFrom("CardStrokeColorDefaultBrush"),
            Child = grid
        };
    }

    /// <summary>The one line under each editor's name: what the last pass found.</summary>
    private static string PanelStateText(bool installed, string state) => state switch
    {
        "installed" or "repaired" => Localization.T("panel.installed"),
        "pending-restart" => Localization.T("panel.restart"),
        "needs-admin" => Localization.T("panel.needsadmin"),
        "needs-bridge" => Localization.T("panel.needsbridge"),
        "no-files" => Localization.T("panel.nofiles"),
        "failed" => Localization.T("panel.failed"),
        "cancelled" => Localization.T("panel.cancelled"),
        "not-installed" => Localization.T("panel.nohost"),
        _ => installed ? Localization.T("panel.installed") : Localization.T("panel.ready")
    };

    private static Brush BrushFrom(string key) =>
        Application.Current.Resources.TryGetValue(key, out var value) && value is Brush brush
            ? brush
            : new SolidColorBrush(Microsoft.UI.Colors.Transparent);

    private async Task CheckAsync()
    {
        if (_entry is null || !_entry.HasRepo) return;

        SetBusy(true, Localization.T("detail.checking"));
        ErrorText.Visibility = Visibility.Collapsed;

        var result = await ReleasesClient.GetLatestAsync(_entry, App.Updates.Channel, CancellationToken.None);
        _release = result.Release;

        if (_release is null)
        {
            AvailableText.Text = "-";
            SizeText.Text = "-";
            PublishedText.Text = "-";
            NotesPanel.Visibility = Visibility.Collapsed;
            InstallButton.IsEnabled = false;

            var severity = result.NotFound || result.RateLimited ? InfoBarSeverity.Error : InfoBarSeverity.Warning;
            SetStatus(severity, result.Message, result.NotFound
                ? "A private repository needs a sign-in, which comes with a later milestone."
                : "");
            SetBusy(false, "");
            return;
        }

        AvailableText.Text = _release.Version + (_release.Prerelease ? " (beta)" : "");
        PaintVersionBar();

        var asset = _release.AppAsset(_entry.Id);
        SizeText.Text = asset is null ? Localization.T("detail.nobuild") : BuildInfo.FormatSize(asset.Size);
        PublishedText.Text = _release.PublishedAt is null ? "-" : _release.PublishedAt.Value.LocalDateTime.ToString("yyyy-MM-dd HH:mm");

        // The changelog is a pair in the catalog, and the panel shows the one the switch is on.
        var notes = Localization.Pick(_release.Notes, _release.NotesAr);
        var prose = string.IsNullOrWhiteSpace(notes) ? Localization.T("detail.nonotes") : notes;
        Prose.Fill(NotesHost, prose);
        FillShots(_release.Screenshots);
        PaintHero();
        ShowIcon(_release.IconUrl);
        NotesPanel.Visibility = Visibility.Visible;
        NotesToggle.Visibility = prose.Length > 400 ? Visibility.Visible : Visibility.Collapsed;
        FillFacts();
        FillReqs();
        SubtitleText.Text = Subtitle();

        var installed = InstalledStore.Load();
        installed.TryGetValue(_id, out var state);
        var installedVersion = state?.Version ?? "";

        // An installed app that is already current is not an install. The button goes away
        // and Open is the only action, the same as the row in the list.
        InstallButton.Visibility = Visibility.Visible;

        if (asset is null)
        {
            // Nothing to install: the button does not exist, rather than sitting there dead.
            InstallButton.Visibility = Visibility.Collapsed;
            SetStatus(InfoBarSeverity.Warning, Localization.T("detail.nobuild"),
                Localization.T("detail.nobuild.body"));
        }
        else if (string.IsNullOrEmpty(installedVersion))
        {
            InstallButton.Content = Localization.T("action.install") + " " + _release.Version;
            InstallButton.IsEnabled = !_busy;
            SetStatus(InfoBarSeverity.Informational, string.Format(Localization.T("detail.ready"), _release.Version),
                string.Format(Localization.T("detail.ready.body"), BuildInfo.FormatSize(asset.Size)));
        }
        else if (VersionUtil.Compare(_release.Version, installedVersion) > 0)
        {
            InstallButton.Content = Localization.T("action.update") + " " + _release.Version;
            InstallButton.IsEnabled = !_busy;
            SetStatus(InfoBarSeverity.Informational, string.Format(Localization.T("detail.updateavail"), installedVersion, _release.Version), "");
        }
        else
        {
            InstallButton.Visibility = Visibility.Collapsed;
            OpenButton.IsEnabled = !_busy;
            SetStatus(InfoBarSeverity.Success, Localization.T("state.uptodate"), string.Format(Localization.T("detail.uptodate.body"), installedVersion));
        }

        SetBusy(false, "");
    }

    private async void Install_Click(object sender, RoutedEventArgs e) => await InstallAsync();

    private async Task InstallAsync()
    {
        if (_entry is null || _release is null) return;

        var asset = _release.AppAsset(_entry.Id);
        if (asset is null) return;

        // Read before the install moves the pointer, so a new copy that will not start can
        // still name the version to go back to.
        var pointerBefore = InstallService.CurrentVersion(_entry.Id);

        // Whether the old build is open right now, so an app update can close it and start
        // the new one instead of leaving the old window in front of him.
        var oldFolder = string.IsNullOrEmpty(pointerBefore) ? "" : InstallService.VersionFolder(_entry.Id, pointerBefore);
        var appWasRunning = !string.IsNullOrEmpty(oldFolder) &&
                            !string.Equals(_entry.Id, "matbo-hub", StringComparison.OrdinalIgnoreCase) &&
                            AppRelauncher.IsRunningUnder(oldFolder);

        // A running app that is in the middle of work is not closed without asking.
        var agreedToClose = false;
        if (appWasRunning)
        {
            var activity = await AppActivity.CheckAsync(_entry.Id, oldFolder);
            if (activity.Busy)
            {
                if (!await AskToCloseBusyAsync(_entry.Name, activity.Reason)) return;
                agreedToClose = true;
            }
        }

        // In the profile rather than %TEMP%, so a download that stops can resume on the
        // next attempt instead of being cleaned up by Windows.
        var temp = Path.Combine(Log.DataDirectory, "downloads", $"{_entry.Id}-{_release.Version}");
        SetBusy(true, string.Format(Localization.T("detail.downloading"), asset.Name));
        ErrorText.Visibility = Visibility.Collapsed;
        DownloadBar.IsIndeterminate = false;
        DownloadBar.Value = 0;

        // The transfer belongs to the app, not to this page: leaving the page does not stop it,
        // coming back finds it still running, and a second press joins it instead of starting a
        // second one over the same files.
        _startedHere = true;
        var download = await TransferService.StartAsync(_entry.Id, _entry.Name, _release.Version, _release, asset, temp);

        if (download.Cancelled)
        {
            SetBusy(false, "");
            SetStatus(InfoBarSeverity.Warning, Localization.T("transfer.stage.cancelled"), Localization.T("transfer.cancelled"));
            return;
        }

        if (!download.Ok || string.IsNullOrEmpty(download.FilePath))
        {
            SetBusy(false, "");
            SetStatus(InfoBarSeverity.Error, Localization.T("detail.downloadrefused"), download.Message);
            ShowError(download.Message);
            return;
        }

        ProgressText.Text = Localization.T("detail.verifying");
        TransferService.Mark(TransferStage.Installing);

        var install = await InstallService.RequestInstallAsync(_entry.Id, _release.Version, download.FilePath!, download.Sha256);
        SetBusy(false, "");
        TransferService.Mark(install.Ok ? TransferStage.Done : TransferStage.Failed, install.Message);

        if (install.Cancelled)
        {
            SetStatus(InfoBarSeverity.Warning, Localization.T("detail.installcancelled"), install.Message);
            return;
        }

        if (!install.Ok)
        {
            // A failed install is one of the things the Hub reports without being asked.
            AutoReport.Failure("install", _entry.Id, $"Install failed: {install.Message}");
            SetStatus(InfoBarSeverity.Error, Localization.T("detail.installfailed"), install.Message);
            ShowError(install.Message);
            return;
        }

        // The downloaded zip is no longer deleted here: the elevated install moves it into
        // the archive folder, so a bad release can be put back later.

        var isHub = string.Equals(_entry.Id, "matbo-hub", StringComparison.OrdinalIgnoreCase);
        if (isHub)
        {
            ShortcutService.PointAt(install.ExePath);
        }
        else
        {
            // An unpackaged app has no Start menu entry of its own, and Windows will not make
            // one, so the install writes it: named from the catalog, pointing at this version's
            // exe, with the app's own icon. An update rewrites it, because the version folder
            // it pointed at is deleted right after.
            ShortcutService.EnsureApp(_entry.Name, install.ExePath);
        }

        // The entry in Settings > Apps, written from this unelevated process so it lands in the
        // hive of the person who asked for the install.
        InstalledAppsService.Sync();

        RefreshInstalled();

        // The new state lands rather than appearing: the same fade and rise the rest of the Hub uses.
        Motion.Landed(InstalledText);

        if (isHub)
        {
            // The running window is still the old build. A detached step waits for this copy
            // to exit, starts the new build, and puts the previous version back if it will not.
            var runningBefore = InstallService.RunningVersion("matbo-hub");
            if (string.IsNullOrEmpty(runningBefore)) runningBefore = pointerBefore;

            SetStatus(InfoBarSeverity.Success, string.Format(Localization.T("detail.installed"), _entry.Name, _release.Version),
                Localization.T("detail.installed.reopening"));

            if (App.StartUpdateHandoff("matbo-hub", install.ExePath, _release.Version, runningBefore))
            {
                App.Shutdown();
                return;
            }

            SetStatus(InfoBarSeverity.Warning, Localization.T("detail.notreopened"),
                Localization.T("detail.notreopened.body"));
            return;
        }

        // An app that was open when its update landed is closed and started again, so the
        // window in front of him is the new build and not the old one.
        if (appWasRunning)
        {
            // Looked at again: the download took time, and work may have started since the
            // first look. Only a person who said yes to closing it has closed a busy app.
            var now = agreedToClose ? default : await AppActivity.CheckAsync(_entry.Id, oldFolder);
            if (!agreedToClose && now.Busy)
            {
                SetStatus(InfoBarSeverity.Success, string.Format(Localization.T("detail.installed"), _entry.Name, _release.Version),
                    string.Format(Localization.T("detail.busywarn.waiting"), _entry.Name));
                return;
            }

            SetStatus(InfoBarSeverity.Success, string.Format(Localization.T("detail.installed"), _entry.Name, _release.Version),
                Localization.T("detail.installed.relaunching"));
            AppRelauncher.CloseUnder(oldFolder, TimeSpan.FromSeconds(5));
            AppRelauncher.Start(install.ExePath);
            return;
        }

        SetStatus(InfoBarSeverity.Success, string.Format(Localization.T("detail.installed"), _entry.Name, _release.Version),
            string.Format(Localization.T("detail.installed.at"), install.Folder));
    }

    private async void BarCheck_Click(object sender, RoutedEventArgs e)
    {
        // A press is always a real question, even if the last answer came a moment ago: the
        // point of pressing is that he does not trust the last answer.
        BarCheckButton.IsEnabled = false;
        BarCheckState.Text = Localization.T("updates.checking");
        try
        {
            await CheckAsync();
            PaintVersionBar();
        }
        finally
        {
            BarCheckButton.IsEnabled = true;
        }
    }

    /// <summary>The two versions, side by side, and what the last check said.</summary>
    private void PaintVersionBar()
    {
        var installed = InstalledStore.Load();
        var installedVersion = installed.TryGetValue(_id, out var state) && !string.IsNullOrEmpty(state.Version)
            ? state.Version
            : Localization.T("state.notinstalled");
        BarInstalledText.Text = installedVersion;

        var latest = _release?.Version ?? Row()?.AvailableVersion ?? "-";
        BarLatestText.Text = latest;

        if (BarCheckState.Text == Localization.T("updates.checking")) return;

        if (_release is null)
        {
            BarCheckState.Text = "";
            return;
        }

        BarCheckState.Text = installedVersion == latest
            ? Localization.T("updates.noupdates")
            : string.Format(Localization.T("updates.count"), latest);
    }

    private async void Check_Click(object sender, RoutedEventArgs e)
    {
        await CheckAsync();
    }

    /// <summary>
    /// One click, and the log is gone: the server takes it and opens an issue in the logs
    /// repository. If the server is not reachable the pre-filled page opens in the browser, and
    /// if the text will not fit in a link it goes to the clipboard with the link shown.
    /// </summary>
    private async void Report_Click(object sender, RoutedEventArgs e)
    {
        if (_entry is null) return;

        SetBusy(true, Localization.T("detail.sendingreport"));
        var result = await LogReport.SendAsync(_entry.Id, _entry.Name);
        SetBusy(false, "");

        // A dialog that cannot open (a window mid-close) must not take the whole Hub down: this is an async void handler.
        try
        {
            switch (result.Outcome)
            {
                case LogReportOutcome.Sent:
                    await ShowReportDialog(
                        Localization.T("detail.reportsent"),
                        string.Format(Localization.T("detail.reportsent.body"), result.Message),
                        Localization.T("detail.openissue"),
                        result.IssueUrl);
                    break;

                case LogReportOutcome.BrowserOpened:
                    SetStatus(InfoBarSeverity.Success, Localization.T("detail.reportsent"),
                        Localization.T("detail.reportbrowser"));
                    break;

                case LogReportOutcome.ClipboardOnly:
                    CopyToClipboard(result.Text);
                    await ShowReportDialog(
                        Localization.T("detail.reporttoolong"),
                        string.Format(Localization.T("detail.reporttoolong.body"), result.Url),
                        Localization.T("detail.openissue"),
                        result.Url);
                    break;

                default:
                    SetStatus(InfoBarSeverity.Warning, Localization.T("detail.reportfailed"), result.Message);
                    break;
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Report: the result could not be shown ({ex.GetType().Name}: {ex.Message})");
        }
    }

    /// <summary>True when he chose to close the busy app and update anyway.</summary>
    private async Task<bool> AskToCloseBusyAsync(string appName, string reason)
    {
        var dialog = new ContentDialog
        {
            FlowDirection = Localization.Direction,
            Title = string.Format(Localization.T("detail.busywarn.title"), appName),
            Content = new TextBlock
            {
                Text = string.Format(Localization.T("detail.busywarn.body"), appName, reason),
                TextWrapping = TextWrapping.Wrap
            },
            PrimaryButtonText = Localization.T("detail.busywarn.update"),
            CloseButtonText = Localization.T("detail.busywarn.wait"),
            DefaultButton = ContentDialogButton.Close,
            RequestedTheme = ElementTheme.Dark,
            XamlRoot = XamlRoot
        };

        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    private async Task ShowReportDialog(string title, string body, string? linkText, string linkUrl)
    {
        var dialog = new ContentDialog
        {
            FlowDirection = Localization.Direction,
            Title = title,
            Content = new TextBlock
            {
                Text = body,
                TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = true
            },
            CloseButtonText = Localization.T("detail.close"),
            DefaultButton = ContentDialogButton.Close,
            RequestedTheme = ElementTheme.Dark,
            XamlRoot = XamlRoot
        };

        if (!string.IsNullOrEmpty(linkText) && !string.IsNullOrEmpty(linkUrl))
        {
            dialog.PrimaryButtonText = linkText;
            dialog.DefaultButton = ContentDialogButton.Primary;
        }

        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        if (!string.IsNullOrEmpty(linkUrl)) OpenUrl(linkUrl);
    }

    private static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Warn($"Report: {url} could not be opened ({ex.Message})");
        }
    }

    private static void CopyToClipboard(string text)
    {
        try
        {
            var package = new DataPackage();
            package.SetText(text);
            Clipboard.SetContent(package);
        }
        catch (Exception ex)
        {
            Log.Warn($"Report: the clipboard refused the text ({ex.Message})");
        }
    }

    /// <summary>
    /// Takes the app away: files, Start menu entry, the Settings > Apps entry, the Hub's own
    /// record, and the app's data only if he ticked the box. The work is the same
    /// UninstallService that Settings > Apps > Uninstall runs, so the two can never drift.
    /// </summary>
    private async void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (_entry is null) return;

        var installed = InstalledStore.Load();
        if (!installed.ContainsKey(_id)) return;

        var check = new CheckBox
        {
            Content = Localization.T("detail.removedata"),
            IsChecked = false,
            Margin = Tokens.MarginTopXs
        };

        var body = new StackPanel { Spacing = Tokens.SpaceS };
        body.Children.Add(new TextBlock
        {
            Text = string.Format(Localization.T("detail.remove.body"), _entry.Name),
            TextWrapping = TextWrapping.Wrap
        });
        body.Children.Add(check);

        var dialog = new ContentDialog
        {
            FlowDirection = Localization.Direction,
            Title = Localization.T("detail.remove"),
            Content = body,
            PrimaryButtonText = Localization.T("detail.remove"),
            CloseButtonText = Localization.T("detail.close"),
            DefaultButton = ContentDialogButton.Close,
            RequestedTheme = ElementTheme.Dark,
            XamlRoot = XamlRoot
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        var removeData = check.IsChecked == true;
        SetBusy(true, Localization.T("detail.removing"));

        var result = await Task.Run(() => UninstallService.RemoveApp(_id, removeData));
        SetBusy(false, "");

        if (result.Cancelled)
        {
            SetStatus(InfoBarSeverity.Warning, Localization.T("detail.removed"), result.Message);
            return;
        }

        if (!result.Ok)
        {
            SetStatus(InfoBarSeverity.Error, Localization.T("detail.remove"), result.Message);
            ShowError(result.Message);
            return;
        }

        RefreshInstalled();
        _release = null;
        await CheckAsync();
        SetStatus(InfoBarSeverity.Success, Localization.T("detail.removed"), result.Message);
    }

    private void Open_Click(object sender, RoutedEventArgs e) => OpenApp();

    private void OpenApp()
    {
        if (InstallService.OpenInstalled(_id, out var error))
        {
            return;
        }

        if (string.IsNullOrEmpty(error))
        {
            SetStatus(InfoBarSeverity.Warning, Localization.T("detail.nothingtoopen"), Localization.T("detail.nothingtoopen.body"));
            return;
        }

        Log.Warn($"Could not start the installed app: {error}");
        ShowError($"Could not start it: {error}");
    }

    private bool _rollbackArmed;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _rollbackTimer;

    /// <summary>
    /// Rollback asks before it acts. The first press arms the button and says what it would do;
    /// a second press inside six seconds does it. Nothing else in the window can be mistaken for
    /// that second press, and the arming lapses on its own.
    /// </summary>
    private void ArmOrRollback()
    {
        if (_rollbackArmed)
        {
            DisarmRollback();
            RollbackNow();
            return;
        }

        var target = InstallService.PreviousVersionOf(_id);
        if (string.IsNullOrEmpty(target))
        {
            SetStatus(InfoBarSeverity.Warning, Localization.T("detail.rollbackfailed"),
                Localization.T("detail.rollback.none"));
            return;
        }

        _rollbackArmed = true;
        RollbackButton.Content = string.Format(Localization.T("detail.rollback.confirm"), target);
        RollbackButton.Background = new SolidColorBrush(Palette.ButtonFace);
        RollbackButton.Foreground = new SolidColorBrush(Palette.ButtonInk);

        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromSeconds(6);
        timer.IsRepeating = false;
        timer.Tick += (_, _) => DisarmRollback();
        _rollbackTimer = timer;
        timer.Start();
    }

    private void DisarmRollback()
    {
        _rollbackTimer?.Stop();
        _rollbackTimer = null;
        _rollbackArmed = false;
        RollbackButton.Content = Localization.T("detail.rollback");
        RollbackButton.ClearValue(Control.BackgroundProperty);
        RollbackButton.ClearValue(Control.ForegroundProperty);
    }

    private void Rollback_Click(object sender, RoutedEventArgs e) => ArmOrRollback();

    private void RollbackNow()
    {
        var result = InstallService.Rollback(_id);
        if (!result.Ok)
        {
            SetStatus(InfoBarSeverity.Error, Localization.T("detail.rollbackfailed"), result.Message);
            ShowError(result.Message);
            return;
        }

        RefreshInstalled();

        if (string.Equals(_id, "matbo-hub", StringComparison.OrdinalIgnoreCase))
        {
            var runningBefore = InstallService.RunningVersion("matbo-hub");
            var target = InstallService.CurrentVersion("matbo-hub");
            ShortcutService.PointAt(result.ExePath);
            SetStatus(InfoBarSeverity.Success, Localization.T("detail.rolledback"), Localization.T("detail.rolledback.opening"));

            if (App.StartUpdateHandoff("matbo-hub", result.ExePath, target, runningBefore))
            {
                App.Shutdown();
                return;
            }

            SetStatus(InfoBarSeverity.Warning, Localization.T("detail.rolledback.failed"),
                Localization.T("detail.rolledback.failed.body"));
            return;
        }

        SetStatus(InfoBarSeverity.Success, Localization.T("detail.rolledback"), string.Format(Localization.T("detail.rolledback.at"), result.Folder));
    }

    /// <summary>
    /// The transfer's own words: what is left, how fast it is arriving, and how long that leaves.
    /// An average since the start would hide a stall, so the speed is the short window the
    /// transfer reports.
    /// </summary>
    private static string Describe(DownloadProgress report, long fallbackTotal)
    {
        if (report.Stage == DownloadStage.Checking) return Localization.T("transfer.stage.checking");

        var total = report.Total > 0 ? report.Total : fallbackTotal;
        var done = BuildInfo.FormatSize(report.BytesDone);
        var all = BuildInfo.FormatSize(total);

        if (report.BytesPerSecond <= 0 || report.TimeLeft is null)
        {
            return string.Format(Localization.T("transfer.rate.unknown"), done, all);
        }

        return string.Format(Localization.T("transfer.rate"), done, all,
            BuildInfo.FormatSize((long)report.BytesPerSecond), Clock(report.TimeLeft.Value));
    }

    private static string Clock(TimeSpan left)
    {
        if (left.TotalHours >= 1) return $"{(int)left.TotalHours}h {left.Minutes}m";
        if (left.TotalMinutes >= 1) return $"{(int)left.TotalMinutes}m {left.Seconds}s";
        return $"{Math.Max(0, left.Seconds)}s";
    }

    private void OnTransferChanged() => DispatcherQueue.TryEnqueue(ShowTransfer);

    /// <summary>Paints this app's running transfer, wherever it was started and whichever page instance asks.</summary>
    private void ShowTransfer()
    {
        var state = TransferService.Current;
        if (state is null || !string.Equals(state.AppId, _id, StringComparison.OrdinalIgnoreCase)) return;

        if (!state.Running && state.Stage is not TransferStage.Installing)
        {
            // Finished while this page was away or on another path: the page that started it
            // owns the outcome text, a page that only joined it just puts the controls back.
            if (_busy && ProgressPanel.Visibility == Visibility.Visible && !_startedHere) SetBusy(false, "");
            return;
        }

        _busy = true;
        ProgressPanel.Visibility = Visibility.Visible;
        ProgressText.Text = TransferWords.Line(state);
        switch (state.Stage)
        {
            case TransferStage.Downloading:
                DownloadBar.IsIndeterminate = false;
                DownloadBar.Value = Math.Clamp(state.Fraction * 100, 0, 100);
                break;
            case TransferStage.Checking:
                DownloadBar.IsIndeterminate = true;
                break;
            default:
                DownloadBar.IsIndeterminate = false;
                DownloadBar.Value = 100;
                break;
        }

        CancelButton.Visibility = state.Cancellable ? Visibility.Visible : Visibility.Collapsed;
        CancelButton.IsEnabled = !state.CancelRequested;
        CheckButton.IsEnabled = false;
        InstallButton.IsEnabled = false;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        var state = TransferService.Current;

        if (state is null || !state.Cancellable || !TransferService.Cancel())
        {
            // Past the point where stopping is honest: say what can happen instead of
            // pretending the button cancelled something.
            SetStatus(InfoBarSeverity.Informational, Localization.T("transfer.toolate.title"), Localization.T("transfer.toolate"));
            return;
        }

        CancelButton.IsEnabled = false;
        CancelButton.Content = Localization.T("transfer.cancelling");
        ProgressText.Text = Localization.T("transfer.cancelling");
    }

    private void SetBusy(bool busy, string text)
    {
        _busy = busy;
        ProgressPanel.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        DownloadBar.IsIndeterminate = true;
        ProgressText.Text = text;

        CancelButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        CancelButton.IsEnabled = true;
        CancelButton.Content = Localization.T("transfer.cancel");

        CheckButton.IsEnabled = !busy;
        InstallButton.IsEnabled = !busy && _release is not null;

        if (!busy) RefreshInstalled();
        SyncPrimary();
    }

    private void SetStatus(InfoBarSeverity severity, string title, string message)
    {
        StatusBar.Severity = severity;
        StatusBar.Title = title;
        StatusBar.Message = message ?? "";
        StatusBar.IsOpen = true;
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }

    /// <summary>
    /// The Store's Discover more column: the other apps in the list, each with its own icon and
    /// where it stands, and a tap opens that app's page. Built from the rows the Hub already has,
    /// so it never lists something that is not there.
    /// </summary>
    private void FillDiscover()
    {
        DiscoverList.Children.Clear();

        foreach (var row in App.Updates.Rows)
        {
            if (string.IsNullOrEmpty(row.Id)) continue;
            if (string.Equals(row.Id, _id, StringComparison.OrdinalIgnoreCase)) continue;
            DiscoverList.Children.Add(DiscoverRow(row));
        }

        DiscoverCard.Visibility = DiscoverList.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private FrameworkElement DiscoverRow(AppRow row)
    {
        var grid = new Grid { ColumnSpacing = Tokens.SpaceM };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var icon = new Border
        {
            Width = 40,
            Height = 40,
            CornerRadius = new CornerRadius(Tokens.RadiusButton),
            Background = BrushFrom("CardBackgroundFillColorSecondaryBrush"),
            VerticalAlignment = VerticalAlignment.Center
        };
        AppIcons.Fill(icon, row);
        grid.Children.Add(icon);

        var name = new TextBlock
        {
            Text = row.Title,
            FontSize = Tokens.TypeBodySize,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(name, 1);
        grid.Children.Add(name);

        var state = new TextBlock
        {
            Text = row.HasUpdate
                ? Localization.T("detail.updatelabel")
                : !string.IsNullOrEmpty(row.InstalledVersion)
                    ? Localization.T("detail.owned")
                    : Localization.T("detail.free"),
            Opacity = 0.65,
            VerticalAlignment = VerticalAlignment.Center,
            Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"]
        };
        Grid.SetColumn(state, 2);
        grid.Children.Add(state);

        var host = new Border
        {
            Padding = new Thickness(0, 2, 0, 2),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            Child = grid
        };

        var id = row.Id;
        host.Tapped += (_, e) =>
        {
            e.Handled = true;
            Frame.Navigate(typeof(AppDetailPage), id);
        };

        return host;
    }

    /// <summary>
    /// The small facts grid at the bottom of the page, in the Store's manner: a label with its
    /// value under it, as many to a row as the window has room for. Only what the catalog and
    /// the release actually carry is shown, so nothing on it is a placeholder.
    /// </summary>
    private void FillFacts()
    {
        var facts = new List<(string Label, string Value)>();
        if (_entry is not null)
        {
            var publisher = Publisher(_entry);
            if (publisher.Length > 0) facts.Add((Localization.T("detail.publishedby"), publisher));

            var version = _release?.Version ?? Row()?.AvailableVersion ?? "";
            if (version.Length > 0) facts.Add((Localization.T("detail.version"), version));

            if (_release?.PublishedAt is { } published)
            {
                facts.Add((Localization.T("detail.releasedate"), published.LocalDateTime.ToString("d")));
            }

            var category = Localization.Pick(_entry.Category, _entry.CategoryAr);
            if (category.Length > 0) facts.Add((Localization.T("detail.category"), category));

            var asset = _release?.AppAsset(_entry.Id);
            if (asset is not null) facts.Add((Localization.T("detail.approxsize"), BuildInfo.FormatSize(asset.Size)));

            facts.Add((Localization.T("detail.install"), @"C:\Program Files\MatboHub\apps\" + _entry.Id));
            facts.Add((Localization.T("detail.price"), Localization.T("detail.free")));

            if (_entry.HasRepo) facts.Add((Localization.T("detail.source"), "github.com/" + _entry.Repo));
        }

        if (facts.Count == 0)
        {
            FactsCard.Visibility = Visibility.Collapsed;
            return;
        }

        FactsCard.Visibility = Visibility.Visible;
        FillFactGrid(FactsPanel, facts);
    }

    /// <summary>
    /// A facts grid where every label in a band sits on one line and every value under it starts
    /// on the same line. The label row and the value row are the grid's own rows, not a stack per
    /// cell, because a stack per cell puts a value lower the moment its neighbour's label wraps.
    /// </summary>
    private void FillFactGrid(Grid panel, List<(string Label, string Value)> facts)
    {
        panel.Children.Clear();
        panel.ColumnDefinitions.Clear();
        panel.RowDefinitions.Clear();

        var columns = Math.Max(1, _factColumns);
        var bands = (facts.Count + columns - 1) / columns;

        for (var c = 0; c < columns; c++)
        {
            panel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }

        for (var r = 0; r < bands * 2; r++)
        {
            panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }

        for (var i = 0; i < facts.Count; i++)
        {
            var column = i % columns;
            var band = i / columns;

            var label = new TextBlock
            {
                Text = facts[i].Label,
                Opacity = 0.65,
                TextWrapping = TextWrapping.Wrap,
                Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"]
            };
            Grid.SetColumn(label, column);
            Grid.SetRow(label, band * 2);
            panel.Children.Add(label);

            var value = new TextBlock
            {
                Text = facts[i].Value,
                TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = true,
                Margin = new Thickness(0, 2, 0, 0),
                Style = (Style)Application.Current.Resources["BodyTextBlockStyle"]
            };
            Grid.SetColumn(value, column);
            Grid.SetRow(value, band * 2 + 1);
            panel.Children.Add(value);
        }
    }

    /// <summary>
    /// What the app does, one line each, from the app's own record. An app with no list gets no
    /// block at all rather than a made-up one.
    /// </summary>
    private void FillFeatures()
    {
        FeaturesList.Children.Clear();

        var lines = new List<string>();
        if (_entry is not null)
        {
            var arabic = Localization.IsArabic && _entry.FeaturesAr.Count > 0;
            foreach (var line in arabic ? _entry.FeaturesAr : _entry.Features)
            {
                if (!string.IsNullOrWhiteSpace(line)) lines.Add(line.Trim());
            }
        }

        if (lines.Count == 0)
        {
            FeaturesPanel.Visibility = Visibility.Collapsed;
            return;
        }

        foreach (var line in lines)
        {
            var grid = new Grid { ColumnSpacing = Tokens.SpaceS };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            grid.Children.Add(new TextBlock
            {
                Text = "•",
                Opacity = 0.6,
                Style = (Style)Application.Current.Resources["BodyTextBlockStyle"]
            });

            var text = new TextBlock
            {
                Text = line,
                TextWrapping = TextWrapping.Wrap,
                Opacity = 0.85,
                Style = (Style)Application.Current.Resources["BodyTextBlockStyle"]
            };
            Grid.SetColumn(text, 1);
            grid.Children.Add(text);

            FeaturesList.Children.Add(grid);
        }

        _featuresOpen = false;
        FeaturesList.MaxHeight = 220;
        FeaturesToggle.Content = Localization.T("detail.showmore");
        FeaturesToggle.Visibility = lines.Count > 4 ? Visibility.Visible : Visibility.Collapsed;
        FeaturesPanel.Visibility = Visibility.Visible;
    }

    private void FeaturesToggle_Click(object sender, RoutedEventArgs e)
    {
        _featuresOpen = !_featuresOpen;
        FeaturesList.MaxHeight = _featuresOpen ? double.PositiveInfinity : 220;
        FeaturesToggle.Content = Localization.T(_featuresOpen ? "detail.showless" : "detail.showmore");
    }

    /// <summary>
    /// What the app needs, from the project it is built from (TargetPlatformMinVersion 10.0.19041,
    /// win-x64, WindowsAppSDKSelfContained false and SelfContained false, Windows App SDK 2.7), so
    /// the page states a requirement only where there is one.
    /// </summary>
    private void FillReqs()
    {
        var facts = new List<(string Label, string Value)>
        {
            (Localization.T("detail.os"), Localization.T("detail.req.os")),
            (Localization.T("detail.arch"), Localization.T("detail.req.arch")),
            (Localization.T("detail.runtime"), Localization.T("detail.req.runtime"))
        };

        FillFactGrid(ReqsPanel, facts);
    }

    private AppRow? Row() => App.Updates.Rows.FirstOrDefault(r => r.Id == _id);

    /// <summary>Who publishes the app: the account the repository lives under.</summary>
    private static string Publisher(RegistryEntry entry)
    {
        if (!entry.HasRepo) return "";
        var cut = entry.Repo.IndexOf('/');
        return cut > 0 ? entry.Repo.Substring(0, cut) : entry.Repo;
    }

    /// <summary>What the Store puts under the name: what kind of app it is, its version and size.</summary>
    private string Subtitle()
    {
        var parts = new List<string>();

        if (_entry is not null)
        {
            var category = Localization.Pick(_entry.Category, _entry.CategoryAr);
            if (category.Length > 0) parts.Add(category);
        }

        var version = _release?.Version ?? Row()?.AvailableVersion ?? "";
        if (version.Length > 0) parts.Add("v" + version);

        var asset = _entry is null ? null : _release?.AppAsset(_entry.Id);
        if (asset is not null)
        {
            parts.Add(BuildInfo.FormatSize(asset.Size));
        }
        else if (Row() is { Size: > 0 } row)
        {
            parts.Add(BuildInfo.FormatSize(row.Size));
        }

        parts.Add(Localization.T("detail.free"));
        return string.Join(" · ", parts);
    }

    /// <summary>
    /// The control beside the action: the release page on the clipboard, so it can be pasted
    /// to whoever needs it.
    /// </summary>
    private void Share_Click(object sender, RoutedEventArgs e)
    {
        if (_entry is null || !_entry.HasRepo) return;

        var url = string.IsNullOrEmpty(_release?.Tag)
            ? $"https://github.com/{_entry.Repo}/releases"
            : $"https://github.com/{_entry.Repo}/releases/tag/{_release?.Tag}";

        CopyToClipboard(url);
        SetStatus(InfoBarSeverity.Success, Localization.T("detail.shared"), Localization.T("detail.shared.body"));
    }

    /// <summary>The arrow beside the pictures moves the row on by most of a screen, then wraps.</summary>
    private void ShotsNext_Click(object sender, RoutedEventArgs e)
    {
        var step = Math.Max(320, ShotsScroller.ViewportWidth * 0.8);
        var max = Math.Max(0, ShotsScroller.ScrollableWidth);
        var target = ShotsScroller.HorizontalOffset >= max - 8 ? 0 : ShotsScroller.HorizontalOffset + step;
        ShotsScroller.ChangeView(target > max ? max : target, null, null);
    }

    private void DescToggle_Click(object sender, RoutedEventArgs e)
    {
        _descOpen = !_descOpen;
        DescText.MaxHeight = _descOpen ? double.PositiveInfinity : 96;
        DescToggle.Content = Localization.T(_descOpen ? "detail.showless" : "detail.showmore");
    }

    private void NotesToggle_Click(object sender, RoutedEventArgs e)
    {
        _notesOpen = !_notesOpen;
        NotesHost.MaxHeight = _notesOpen ? double.PositiveInfinity : 260;
        NotesToggle.Content = Localization.T(_notesOpen ? "detail.showless" : "detail.showmore");
    }

    /// <summary>
    /// The screenshots published with the release. They are drawn only on this page and only
    /// for this app, decoded small so a phone-sized screen does not pull a full image for a
    /// thumbnail, and capped at six. An app with none yet gets one quiet line in place of the
    /// strip, never an empty row.
    /// </summary>
    private void FillShots(System.Collections.Generic.IEnumerable<string>? urls)
    {
        ShotsStrip.Children.Clear();

        var list = new System.Collections.Generic.List<string>();
        foreach (var url in urls ?? System.Array.Empty<string>())
        {
            if (string.IsNullOrWhiteSpace(url) || list.Count >= 6) continue;
            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out _)) continue;
            list.Add(url.Trim());
        }

        if (list.Count == 0)
        {
            ShotsPanel.Visibility = Visibility.Collapsed;
            ShotsEmpty.Visibility = Visibility.Visible;
            return;
        }

        for (var index = 0; index < list.Count; index++)
        {
            var url = list[index];
            // The frame takes its height from the window it holds, so a panel is never a crop of
            // somebody's UI with a row sliced off the bottom. The width is fixed and generous
            // enough that the app's own text is readable without opening the picture.
            // The height is set the moment the picture says how tall it is, so the frame never
            // measures as an empty strip before the image arrives.
            var bitmap = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage
            {
                UriSource = new Uri(url),
                DecodePixelWidth = 1120
            };

            var image = new Image
            {
                Width = 560,
                Stretch = Microsoft.UI.Xaml.Media.Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Source = bitmap
            };

            bitmap.ImageOpened += (sender, _) =>
            {
                if (sender is Microsoft.UI.Xaml.Media.Imaging.BitmapImage opened && opened.PixelWidth > 0)
                {
                    image.Height = 560.0 * opened.PixelHeight / opened.PixelWidth;
                }
            };

            // The caption is part of the panel: it says the one thing this screen is for, and
            // it is written for the panel rather than taken from the release.
            var panel = new StackPanel
            {
                Spacing = 10,
                VerticalAlignment = VerticalAlignment.Top
            };

            var caption = Models.ShotCaptions.For(_entry?.Id ?? "", index);
            if (!string.IsNullOrEmpty(caption))
            {
                panel.Children.Add(new TextBlock
                {
                    Text = caption,
                    Width = 560,
                    FontSize = 14,
                    FontWeight = Tokens.TypeTitleFontWeight,
                    MaxLines = 1,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
            }

            panel.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(Tokens.RadiusButton),
                VerticalAlignment = VerticalAlignment.Top,
                Child = image
            });

            // The panel is one object, the way the Store draws it: the caption and the app's own
            // window sitting in the same neutral field every card and tile wears, so a row of
            // panels for one app reads as a set without being tinted by the app's id.
            var field = new Border
            {
                CornerRadius = new CornerRadius(Tokens.RadiusCard),
                Padding = new Thickness(16, 14, 16, 16),
                Background = HomeSections.TileGradient(),
                BorderThickness = new Thickness(1),
                BorderBrush = new SolidColorBrush(Palette.Surface),
                VerticalAlignment = VerticalAlignment.Top,
                Child = panel
            };

            ShotsStrip.Children.Add(field);
        }

        ShotsEmpty.Visibility = Visibility.Collapsed;
        ShotsPanel.Visibility = Visibility.Visible;
    }
}

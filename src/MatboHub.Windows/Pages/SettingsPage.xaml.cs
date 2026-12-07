using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using MatboHub.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MatboHub.Pages;

public sealed partial class SettingsPage : Page
{
    public SettingsPage()
    {
        InitializeComponent();

        // The whole page follows the language, not only its words.
        FlowDirection = Localization.Direction;
        Loaded += (_, _) =>
        {
            Localization.Apply(this);
            LanguageBox.SelectedIndex = Localization.IsArabic ? 1 : 0;
        };
        Load();
        VersionText.Text = "MatboHub " + (typeof(SettingsPage).Assembly.GetName().Version?.ToString() ?? Localization.T("settings.version.unknown")) +
                           " · data folder: " + Log.DataDirectory;
        LoadHelperState();

        // Where the log is, said on the page rather than left to be found: the same folder every
        // app in the family writes to.
        LogFolderText.Text = Log.SharedDirectory;
    }

    /// <summary>
    /// The one log button: every app's own log, whole, into one file in the shared folder, and the
    /// folder opens on it. Nothing is sent anywhere, so there is nothing to confirm first.
    /// </summary>
    private void SaveLog_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var result = LogBundle.Save();
            LogBar.Severity = InfoBarSeverity.Success;
            LogBar.Title = Localization.T("log.saved");
            LogBar.Message = result.FilePath + " - " + result.Parts.Count + " " + Localization.T("log.parts") +
                             " - " + (result.Bytes / 1024).ToString("N0") + " KB";
            LogBar.IsOpen = true;
            LogBundle.ShowInFolder(result.FilePath);
        }
        catch (Exception ex)
        {
            Log.Error("Log file: it could not be written", ex);
            LogBar.Severity = InfoBarSeverity.Error;
            LogBar.Title = Localization.T("log.failed");
            LogBar.Message = ex.Message;
            LogBar.IsOpen = true;
        }
    }

    /// <summary>
    /// Whether updates can install without a permission prompt, said plainly, with the one
    /// button that fixes it when they cannot.
    /// </summary>
    private async void LoadHelperState()
    {
        // Asking the helper takes a moment when it is registered but not running; the page
        // should not wait on that.
        var state = await Task.Run(() => HelperTask.Query());

        if (state.Registered && state.Running)
        {
            HelperText.Text = Localization.T("settings.helper.ready");
        }
        else if (state.Registered)
        {
            HelperText.Text = Localization.T("settings.helper.notrunning");
        }
        else
        {
            HelperText.Text = Localization.T("settings.helper.notregistered");
        }

        if (!string.IsNullOrEmpty(state.TaskExe))
        {
            HelperText.Text += "\n" + string.Format(Localization.T("settings.helper.task"), state.TaskExe);
        }

        if (!state.KeyPresent)
        {
            HelperText.Text += "\n" + Localization.T("settings.helper.nokey");
        }
    }

    private async void RepairHelper_Click(object sender, RoutedEventArgs e)
    {
        HelperBar.IsOpen = true;
        HelperBar.Severity = InfoBarSeverity.Informational;
        HelperBar.Title = Localization.T("settings.helper.settingup");
        HelperBar.Message = Localization.T("settings.helper.settingup.body");

        var worked = await Task.Run(() =>
        {
            var ok = HelperTask.RequestRegistration(out var text);
            return (Ok: ok, Message: text);
        });

        HelperBar.Severity = worked.Ok ? InfoBarSeverity.Success : InfoBarSeverity.Warning;
        HelperBar.Title = worked.Ok ? Localization.T("settings.helper.ok") : Localization.T("settings.helper.failed");
        HelperBar.Message = worked.Message;
        LoadHelperState();
    }

    private void RefreshHelper_Click(object sender, RoutedEventArgs e)
    {
        LoadHelperState();
    }

    private void Load()
    {
        var settings = SettingsStore.Load();
        PrimaryBox.Text = settings.PrimarySource;
        FallbackBox.Text = settings.FallbackSource;
        ChannelBox.SelectedIndex = string.Equals(settings.Channel, "beta", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        ChannelBox.SelectionChanged += Channel_Changed;
        AutoReportToggle.IsOn = settings.AutoReport;
        AnimToggle.IsOn = settings.HubAnimation;
        AnimWindowsHint.Visibility = Motion.WindowsAllows ? Visibility.Collapsed : Visibility.Visible;
        AutoUpdateToggle.IsOn = settings.AutoUpdate && !BuildInfo.IsPublic;

        // The public build has no automatic install, so the switch is replaced by a button.
        AutoUpdatePanel.Visibility = BuildInfo.IsPublic ? Visibility.Collapsed : Visibility.Visible;
        PublicUpdatePanel.Visibility = BuildInfo.IsPublic ? Visibility.Visible : Visibility.Collapsed;

        // Read from Windows, never from a stored copy: the switch has to show what the machine
        // will actually do at the next sign-in.
        _startupLoaded = false;
        StartupToggle.IsOn = StartupService.IsEnabled();
        _startupLoaded = true;
        FillIntervals(settings.CheckIntervalMinutes);
    }

    /// <summary>The five intervals the Hub offers, in minutes. Nothing in between.</summary>
    private static readonly int[] Intervals = { 1, 5, 10, 30, 60 };

    private void FillIntervals(int current)
    {
        IntervalBox.Items.Clear();
        foreach (var minutes in Intervals)
        {
            IntervalBox.Items.Add(IntervalText(minutes));
        }

        var index = Array.IndexOf(Intervals, current);
        IntervalBox.SelectedIndex = index >= 0 ? index : 1;
    }

    private static string IntervalText(int minutes) =>
        minutes == 1
            ? Localization.T("settings.minutes.one")
            : minutes == 60
                ? Localization.T("settings.minutes.hour")
                : string.Format(Localization.T("settings.minutes.n"), minutes);

    private void Interval_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (IntervalBox.SelectedIndex < 0) return;

        var settings = SettingsStore.Load();
        var minutes = Intervals[Math.Clamp(IntervalBox.SelectedIndex, 0, Intervals.Length - 1)];
        if (settings.CheckIntervalMinutes == minutes) return;

        settings.CheckIntervalMinutes = minutes;
        SettingsStore.Save(settings);
        Motion.Refresh();
        App.Updates.Restart();
        SavedBar.Title = Localization.T("settings.saved");
        SavedBar.Message = Localization.T("settings.saved.body");
        SavedBar.IsOpen = true;
    }

    private bool _startupLoaded;

    private void Startup_Toggled(object sender, RoutedEventArgs e)
    {
        // The first set comes from the registry, not from him.
        if (!_startupLoaded) return;

        var wanted = StartupToggle.IsOn;
        if (StartupService.Apply(wanted, out var message)) return;

        StartupBar.Title = Localization.T("startup.failed");
        StartupBar.Message = message;
        StartupBar.Severity = InfoBarSeverity.Warning;
        StartupBar.IsOpen = true;

        // Put the switch back on what Windows says, so it never claims a state that is not there.
        _startupLoaded = false;
        StartupToggle.IsOn = StartupService.IsEnabled();
        _startupLoaded = true;
    }

    /// <summary>
    /// The channel saves the moment it moves. It used to be written only by the Save button at the
    /// bottom of the page, so a switch he made looked applied, was never stored, and was gone the
    /// next time the page opened. A choice about which builds he gets should not need a second press.
    /// </summary>
    private void Channel_Changed(object sender, SelectionChangedEventArgs e)
    {
        try
        {
            var wanted = ChannelBox.SelectedIndex == 1 ? "beta" : "stable";
            var settings = SettingsStore.Load();
            if (string.Equals(settings.Channel, wanted, StringComparison.OrdinalIgnoreCase)) return;

            settings.Channel = wanted;
            SettingsStore.Save(settings);
            App.Updates.Restart();

            SavedBar.Title = Localization.T("settings.saved");
            SavedBar.Message = Localization.T("settings.saved.body");
            SavedBar.IsOpen = true;
        }
        catch (Exception ex)
        {
            Log.Warn($"Settings: the channel could not be saved ({ex.Message})");
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        // Read the file, change the three fields this page owns, write it back. Building a
        // fresh settings object here would quietly reset the language, the window size and
        // anything else another part of the Hub keeps in the same file.
        var settings = SettingsStore.Load();
        settings.PrimarySource = PrimaryBox.Text.Trim();
        settings.FallbackSource = FallbackBox.Text.Trim();
        settings.Channel = ChannelBox.SelectedIndex == 1 ? "beta" : "stable";
        settings.AutoReport = AutoReportToggle.IsOn;
        settings.HubAnimation = AnimToggle.IsOn;
        Motion.Refresh();
        settings.AutoUpdate = AutoUpdateToggle.IsOn && !BuildInfo.IsPublic;
        settings.CheckIntervalMinutes = Intervals[Math.Clamp(IntervalBox.SelectedIndex, 0, Intervals.Length - 1)];

        SettingsStore.Save(settings);
        Log.Info("Settings: saved, channel " + settings.Channel +
                 ", auto report " + (settings.AutoReport ? "on" : "off") +
                 ", automatic install " + (settings.AutoUpdate ? "on" : "off") +
                 ", check every " + settings.CheckIntervalMinutes + " min" +
                 ", animation " + (settings.HubAnimation ? "on" : "off"));
        App.Updates.Restart();
        SavedBar.Title = Localization.T("settings.saved");
        SavedBar.Message = Localization.T("settings.saved.body");
        SavedBar.IsOpen = true;
    }

    private async void Check_Click(object sender, RoutedEventArgs e)
    {
        await App.Updates.CheckAsync();
    }

    private string? _publicTarget;

    /// <summary>
    /// The public build's only way to look for an update. It reads the release feed and says
    /// what it found: version, size and the first line of the notes. It installs nothing; the
    /// install is a second press, on the page of the app.
    /// </summary>
    private async void PublicCheck_Click(object sender, RoutedEventArgs e)
    {
        PublicCheckButton.IsEnabled = false;
        PublicInstallButton.Visibility = Visibility.Collapsed;
        _publicTarget = null;

        try
        {
            await App.Updates.CheckAsync(true);

            var found = App.Updates.Rows.Where(r => r.HasUpdate).ToList();
            if (found.Count == 0)
            {
                PublicUpdateText.Text = App.Updates.IsOffline
                    ? Localization.T("public.update.offline")
                    : Localization.T("public.update.none");
                return;
            }

            var lines = new System.Text.StringBuilder();
            foreach (var row in found)
            {
                var notes = Localization.IsArabic && !string.IsNullOrWhiteSpace(row.NotesAr) ? row.NotesAr : row.Notes;
                var first = (notes ?? "").Replace("\r", "").Split('\n')
                    .Select(l => l.Trim().TrimStart('#', '-', '*', ' ')).FirstOrDefault(l => l.Length > 0) ?? "";

                lines.AppendLine($"{row.Title} {row.AvailableVersion} ({BuildInfo.FormatSize(row.Size)})");
                if (first.Length > 0) lines.AppendLine(first);
            }

            PublicUpdateText.Text = lines.ToString().TrimEnd();
            _publicTarget = found.Count == 1 ? found[0].Id : "";
            PublicInstallButton.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            Log.Error("Settings: the manual update check failed", ex);
            PublicUpdateText.Text = Localization.T("public.update.offline");
        }
        finally
        {
            PublicCheckButton.IsEnabled = true;
        }
    }

    private void PublicInstall_Click(object sender, RoutedEventArgs e)
    {
        if (_publicTarget is null) return;

        if (_publicTarget.Length > 0) Frame.Navigate(typeof(AppDetailPage), _publicTarget);
        else Frame.Navigate(typeof(UpdatesPage));
    }

    /// <summary>
    /// Switching here is the same switch as the one at the bottom of the rail: the whole
    /// interface changes at once and nothing restarts.
    /// </summary>
    private void Language_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (LanguageBox.SelectedIndex < 0) return;

        Localization.Set(LanguageBox.SelectedIndex == 1 ? HubLanguage.Arabic : HubLanguage.English);
    }

    /// <summary>
    /// A plain-text summary on the clipboard, so he can paste it when asking about anything
    /// instead of being asked to go and find the values himself.
    /// </summary>
    private async void CopySettings_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var settings = SettingsStore.Load();
            var installed = InstalledStore.Load();
            // Asking the helper can block for a long time when it is registered but not
            // answering, so it never runs on the UI thread.
            var state = await Task.Run(() => HelperTask.Query());

            var text = new System.Text.StringBuilder();
            text.AppendLine("MatboHub settings");
            text.AppendLine($"Hub version: {typeof(SettingsPage).Assembly.GetName().Version}");
            text.AppendLine($"Channel: {settings.Channel}");
            text.AppendLine($"Check every: {settings.CheckIntervalMinutes} min");
            text.AppendLine($"Primary source: {settings.PrimarySource}");
            text.AppendLine($"Fallback source: {settings.FallbackSource}");
            text.AppendLine($"Window: {settings.WindowWidth}x{settings.WindowHeight}, maximized={settings.WindowMaximized}");
            text.AppendLine($"Helper: registered={state.Registered}, running={state.Running}, task={state.TaskExe}");
            text.AppendLine($"Helper task principal: {HelperTask.Principal}");
            text.AppendLine($"Data folder: {Log.DataDirectory}");
            text.AppendLine($"Install root: {InstallService.InstallRoot}");
            text.AppendLine("Installed: " + (installed.Count == 0
                ? "nothing yet"
                : string.Join(", ", installed.Select(pair => $"{pair.Key} {pair.Value.Version}"))));

            var perf = PerfProbe.Summary();
            if (perf.Length > 0)
            {
                text.AppendLine("Frame times:");
                text.AppendLine(perf);
            }

            var package = new Windows.ApplicationModel.DataTransfer.DataPackage();
            package.SetText(text.ToString());
            Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(package);
            Windows.ApplicationModel.DataTransfer.Clipboard.Flush();

            SavedBar.Title = Localization.T("settings.copied");
            SavedBar.Message = Localization.T("settings.copied.body");
            SavedBar.Severity = InfoBarSeverity.Success;
            SavedBar.IsOpen = true;
        }
        catch (Exception ex)
        {
            Log.Error("Settings: the summary could not be copied", ex);
            SavedBar.Title = Localization.T("settings.copyfailed");
            SavedBar.Message = ex.Message;
            SavedBar.Severity = InfoBarSeverity.Warning;
            SavedBar.IsOpen = true;
        }
    }

    /// <summary>
    /// The one report a person asks for. It is built here, shown as a list of what is inside,
    /// and sent only if they press Send. Cancelling sends nothing.
    /// </summary>
    private async void FullReport_Click(object sender, RoutedEventArgs e)
    {
        FullReportButton.IsEnabled = false;
        try
        {
            var report = await Task.Run(FullReport.Build);

            var contents = new System.Text.StringBuilder();
            contents.AppendLine(Localization.T("report.dialog.body"));
            contents.AppendLine();
            foreach (var line in report.Included)
            {
                contents.AppendLine("- " + line);
            }
            contents.AppendLine();
            contents.Append(Localization.T("report.dialog.size") + " " + report.Characters.ToString("N0") +
                            " " + Localization.T("report.dialog.chars"));

            var dialog = new ContentDialog
            {
                Title = Localization.T("report.dialog.title"),
                Content = new TextBlock
                {
                    Text = contents.ToString(),
                    TextWrapping = TextWrapping.Wrap,
                    IsTextSelectionEnabled = true
                },
                PrimaryButtonText = Localization.T("report.dialog.send"),
                CloseButtonText = Localization.T("report.dialog.cancel"),
                DefaultButton = ContentDialogButton.Close,
                FlowDirection = Localization.Direction,
                XamlRoot = XamlRoot
            };

            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

            var attempt = await FullReport.SendAsync(report);
            if (attempt.Ok)
            {
                ReportBar.Severity = InfoBarSeverity.Success;
                ReportBar.Title = Localization.T("report.sent");
                ReportBar.Message = attempt.Number > 0
                    ? Localization.T("report.sent.body") + " #" + attempt.Number
                    : Localization.T("report.sent.body");
            }
            else
            {
                ReportBar.Severity = InfoBarSeverity.Warning;
                ReportBar.Title = Localization.T("report.failed");
                ReportBar.Message = attempt.Message;
            }

            ReportBar.IsOpen = true;
        }
        catch (Exception ex)
        {
            Log.Warn($"Report: the report could not be built ({ex.GetType().Name}: {ex.Message})");
            ReportBar.Severity = InfoBarSeverity.Warning;
            ReportBar.Title = Localization.T("report.failed");
            ReportBar.Message = ex.Message;
            ReportBar.IsOpen = true;
        }
        finally
        {
            FullReportButton.IsEnabled = true;
        }
    }

    private void OpenData_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(Log.DataDirectory);
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{Log.DataDirectory}\"",
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Log.Error("Could not open the data folder", ex);
        }
    }
}

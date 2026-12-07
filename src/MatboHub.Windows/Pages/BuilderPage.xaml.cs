using System;
using Matbo.Design;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MatboHub.Models;
using MatboHub.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using Path = System.IO.Path;

namespace MatboHub.Pages;

public sealed partial class BuilderPage : Page
{
    private static readonly SolidColorBrush Success = new(Microsoft.UI.ColorHelper.FromArgb(255, 15, 123, 15));
    private static readonly SolidColorBrush Critical = new(Microsoft.UI.ColorHelper.FromArgb(255, 196, 43, 28));
    private static readonly SolidColorBrush Accent = new(Microsoft.UI.ColorHelper.FromArgb(255, 0, 95, 184));
    private static readonly SolidColorBrush Muted = new(Microsoft.UI.ColorHelper.FromArgb(255, 138, 138, 138));
    private static readonly SolidColorBrush White = new(Microsoft.UI.ColorHelper.FromArgb(255, 255, 255, 255));

    private static readonly string[] Glyphs = { "\uE714", "\uE7C3", "\uE8F1", "\uE7B8", "\uE8A5", "\uE8F4" };

    private readonly ObservableCollection<BuildRow> _rows = new();
    private readonly StringBuilder _log = new();
    private readonly DispatcherTimer _elapsedTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _cursorTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly List<Border> _stepCircles = new();
    private readonly List<FontIcon> _stepIcons = new();
    private readonly List<TextBlock> _stepNumbers = new();
    private readonly List<TextBlock> _stepLabels = new();

    private CancellationTokenSource? _cts;
    private DateTimeOffset _started;
    private bool _running;
    private bool _cursorOn = true;
    private string _runningId = "";
    private string _activeLogPath = "";

    public BuilderPage()
    {
        InitializeComponent();

        // The whole page follows the language, not only its words.
        FlowDirection = Localization.Direction;
        Loaded += (_, _) => Localization.Apply(this);
        ProjectsList.ItemsSource = _rows;

        _elapsedTimer.Tick += (_, _) =>
        {
            if (!_running) return;
            var span = DateTimeOffset.Now - _started;
            ActiveElapsed.Text = $"{(int)span.TotalMinutes:00}:{span.Seconds:00} elapsed";
        };

        _cursorTimer.Tick += (_, _) =>
        {
            _cursorOn = !_cursorOn;
            RenderLog();
        };

        Loaded += (_, _) =>
        {
            Refresh();
            _ = LoadThisPcAsync();
        };
    }

    private async Task LoadThisPcAsync()
    {
        // The build number, not the registry: no extra package, and it is the number that
        // actually decides what this machine can run.
        var build = Environment.OSVersion.Version.Build;
        var family = build >= 22000 ? "Windows 11" : "Windows 10";
        var release = build switch
        {
            >= 26200 => "25H2",
            >= 26100 => "24H2",
            >= 22631 => "23H2",
            >= 22621 => "22H2",
            >= 22000 => "21H2",
            >= 19045 => "22H2",
            >= 19044 => "21H2",
            _ => ""
        };
        var os = string.IsNullOrEmpty(release) ? family : $"{family} {release}";

        var arch = System.Runtime.InteropServices.RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant();
        var sdk = await Task.Run(DotnetSdk.Version);
        var sdkText = string.IsNullOrEmpty(sdk) ? "no .NET SDK found" : $".NET SDK {sdk} found";

        // The one place the Builder offers to bring the SDK in: only on his machine, only when
        // there is none, and never as a prompt out of nowhere.
        SdkButton.Visibility = string.IsNullOrEmpty(sdk) && BuilderGate.IsUnlocked()
            ? Visibility.Visible
            : Visibility.Collapsed;

        ThisPcText.Text = string.Format(Localization.T("builder.thispc"), $"{os} \u00B7 {arch} \u00B7 {sdkText}") + " \u00B7 " +
                          string.Format(Localization.T("builder.installroot"), InstallService.InstallRoot);
        FooterText.Text = $"Source: Local projects \u00B7 Logs: {Path.Combine(Log.DataDirectory, "builds")}";
    }

    private async void InstallSdk_Click(object sender, RoutedEventArgs e)
    {
        SdkButton.IsEnabled = false;
        try
        {
            var ok = await DotnetSdk.EnsureAsync(line => Log.Info($"Builder: {line}"));
            if (!ok) SdkButton.IsEnabled = true;
        }
        finally
        {
            SdkButton.IsEnabled = true;
            await LoadThisPcAsync();
        }
    }

    private void Refresh()
    {
        _rows.Clear();

        var projects = BuildStore.Projects();
        var failure = BuildStore.LastFailure();
        var built = LocalCatalog.All();
        var busy = _running || BuildLock.IsBusy;

        foreach (var project in projects)
        {
            if (_running && string.Equals(project.Id, _runningId, StringComparison.OrdinalIgnoreCase)) continue;

            var row = new BuildRow
            {
                Id = project.Id,
                Name = project.Name,
                Detail = DetailFor(project),
                IconGlyph = GlyphFor(project.Id),
                IconBackground = TintFor(project.Id),
                ButtonsEnabled = !busy,
                RebuildText = Localization.T("builder.rebuild"),
                BuildText = Localization.T("builder.build")
            };

            var local = built.FirstOrDefault(a => string.Equals(a.Id, project.Id, StringComparison.OrdinalIgnoreCase));
            var failed = failure is not null && string.Equals(failure.ProjectId, project.Id, StringComparison.OrdinalIgnoreCase);

            if (failed)
            {
                row.StatusText = failure!.Message;
                row.StatusGlyph = "\uE711";
                row.StatusGlyphVisibility = Visibility.Visible;
                row.StatusBrush = Critical;
                row.TimeText = FriendlyTime(failure.At);
                row.SubText = string.IsNullOrEmpty(failure.Duration) ? "" : string.Format(Localization.T("builder.stoppedafter"), failure.Duration);
                row.LogButtonText = Localization.T("builder.openlog");
                row.RebuildVisibility = Visibility.Visible;
            }
            else if (local is not null)
            {
                row.StatusText = string.Format(Localization.T("builder.builtlocal"), local.Version);
                row.StatusGlyph = "\uE73E";
                row.StatusGlyphVisibility = Visibility.Visible;
                row.StatusBrush = Success;
                row.TimeText = FriendlyTime(local.BuiltAt);
                row.SubText = string.IsNullOrEmpty(local.Duration) ? "" : string.Format(Localization.T("builder.took"), local.Duration);
                row.LogButtonText = Localization.T("builder.logview");
                row.RebuildVisibility = Visibility.Visible;
            }
            else
            {
                row.StatusText = Localization.T("builder.notbuilt");
                row.StatusGlyphVisibility = Visibility.Collapsed;
                row.StatusBrush = Muted;
                row.TimeText = Localization.T("builder.neverbuilt");
                row.SubText = string.IsNullOrEmpty(project.Version) ? "" : string.Format(Localization.T("builder.versionfrom"), project.Version);
                row.LogButtonVisibility = Visibility.Collapsed;
                row.BuildVisibility = Visibility.Visible;
                row.RebuildVisibility = Visibility.Collapsed;
            }

            if (busy) row.SubText = "One build runs at a time";

            _rows.Add(row);
        }

        var any = _rows.Count > 0;
        ProjectsList.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        EmptyState.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
    }

    private static string DetailFor(BuildProject project)
    {
        var parts = new List<string> { project.Folder };
        if (!string.IsNullOrEmpty(project.Framework)) parts.Add($".NET {project.Framework}");
        parts.Add(project.UsedDotNetDefault ? "no manifest" : BuildManifest.FileName);
        return string.Join(" \u00B7 ", parts);
    }

    private static string GlyphFor(string id) => Glyphs[StableHash.Of(id) % Glyphs.Length];

    // The tile behind a project's glyph is neutral, the same field the cards wear: a project is
    // not a colour, and the glyph already says which one it is.
    private static SolidColorBrush TintFor(string id) =>
        new(Microsoft.UI.ColorHelper.FromArgb(255, 0x3A, 0x3A, 0x3A));

    private static string FriendlyTime(string iso)
    {
        if (!DateTimeOffset.TryParse(iso, out var when)) return "";

        var local = when.ToLocalTime();
        var today = DateTimeOffset.Now.Date;
        if (local.Date == today) return $"Today {local:HH:mm}";
        if (local.Date == today.AddDays(-1)) return $"Yesterday {local:HH:mm}";
        return local.ToString("d MMM HH:mm");
    }

    private async void AddProject_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FolderPicker();
            picker.FileTypeFilter.Add("*");

            if (App.Main is null) return;
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.Main));

            var folder = await picker.PickSingleFolderAsync();
            if (folder is null) return;
            await AddFolderAsync(folder.Path);
        }
        catch (Exception ex)
        {
            Log.Error("Builder: the folder picker failed", ex);
            await ShowMessageAsync("Could not open the folder picker", ex.Message);
        }
    }

    private async void ChooseZip_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FileOpenPicker();
            picker.FileTypeFilter.Add(".zip");

            if (App.Main is null) return;
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.Main));

            var file = await picker.PickSingleFileAsync();
            if (file is null) return;
            await AddZipAsync(file.Path);
        }
        catch (Exception ex)
        {
            Log.Error("Builder: the zip picker failed", ex);
            await ShowMessageAsync("Could not open the file picker", ex.Message);
        }
    }

    private async Task AddFolderAsync(string path)
    {
        var (project, error) = await Task.Run(() => BuildManifest.Read(path));
        if (project is null)
        {
            await ShowMessageAsync("That folder cannot be built", error);
            return;
        }

        BuildStore.AddOrUpdate(project);
        Log.Info($"Builder: added {project.Id} from {path}");
        Refresh();
    }

    private async Task AddZipAsync(string zipPath)
    {
        if (BuildLock.IsBusy)
        {
            await ShowMessageAsync("A build is running", "A zip is unpacked into the Builder's own folder. Add it when the build has finished.");
            return;
        }

        var name = Path.GetFileNameWithoutExtension(zipPath);
        var target = Path.Combine(Log.DataDirectory, "builds", "_staging", name);

        try
        {
            await Task.Run(() =>
            {
                if (Directory.Exists(target)) Directory.Delete(target, true);
                Directory.CreateDirectory(target);
                ZipFile.ExtractToDirectory(zipPath, target);
            });
        }
        catch (Exception ex)
        {
            await ShowMessageAsync("The zip could not be unpacked", ex.Message);
            return;
        }

        await AddFolderAsync(ProjectRootOf(target));
    }

    private static string ProjectRootOf(string staging)
    {
        try
        {
            var folders = Directory.GetDirectories(staging);
            var files = Directory.GetFiles(staging);
            if (folders.Length == 1 && files.Length == 0) return folders[0];
        }
        catch (Exception)
        {
        }

        return staging;
    }

    private void Page_DragOver(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        e.AcceptedOperation = DataPackageOperation.Copy;
        try
        {
            e.DragUIOverride.Caption = "Add to the Builder";
        }
        catch (Exception)
        {
        }
    }

    private async void Page_Drop(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;

        var items = await e.DataView.GetStorageItemsAsync();
        foreach (var item in items)
        {
            if (item is StorageFolder folder)
            {
                await AddFolderAsync(folder.Path);
            }
            else if (item is StorageFile file && file.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                await AddZipAsync(file.Path);
            }
            else
            {
                await ShowMessageAsync("That cannot be built", "Drop a project folder or a .zip.");
            }
        }
    }

    private void RowBuild_Click(object sender, RoutedEventArgs e)
    {
        var id = (sender as Button)?.Tag as string;
        if (string.IsNullOrEmpty(id) || _running) return;

        var project = BuildStore.Projects().FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
        if (project is null) return;

        StartBuild(project);
    }

    private async void RowLog_Click(object sender, RoutedEventArgs e)
    {
        var id = (sender as Button)?.Tag as string;
        if (string.IsNullOrEmpty(id)) return;

        var failure = BuildStore.LastFailure();
        if (failure is not null && string.Equals(failure.ProjectId, id, StringComparison.OrdinalIgnoreCase))
        {
            await ShowLogAsync(failure.LogPath);
            return;
        }

        var local = LocalCatalog.All().FirstOrDefault(a => string.Equals(a.Id, id, StringComparison.OrdinalIgnoreCase));
        await ShowLogAsync(local is null ? "" : BuildStore.LogPathFor(local.Id, local.Version));
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (_running)
        {
            CancelButton.IsEnabled = false;
            CancelButton.Content = Localization.T("builder.stopping");
            _cts?.Cancel();
            return;
        }

        ActiveCard.Visibility = Visibility.Collapsed;
    }

    private async void OpenActiveLog_Click(object sender, RoutedEventArgs e)
    {
        await ShowLogAsync(_activeLogPath);
    }

    private async void StartBuild(BuildProject project)
    {
        if (_running) return;

        // Another page, or an earlier visit to this one, may still be building.
        if (BuildLock.IsBusy)
        {
            await ShowMessageAsync("A build is already running", "One build runs at a time. Wait for it to finish, or stop it first.");
            return;
        }

        _running = true;
        _runningId = project.Id;
        _log.Clear();
        RenderLog();
        CountsText.Text = Localization.T("builder.counters");

        ActiveCard.Visibility = Visibility.Visible;
        ActiveName.Text = project.Name;
        ActiveDetail.Text = DetailFor(project);
        ActiveIcon.Glyph = GlyphFor(project.Id);
        ActiveState.Text = Localization.T("builder.building");
        ActiveState.Foreground = Accent;
        ActiveRing.IsActive = true;
        ActiveRing.Visibility = Visibility.Visible;
        ActiveElapsed.Text = string.Format(Localization.T("builder.elapsed"), "00:00");
        CancelButton.Content = Localization.T("builder.cancel");
        CancelButton.IsEnabled = true;

        RenderSteps();
        Refresh();

        _started = DateTimeOffset.Now;
        _elapsedTimer.Start();
        _cursorTimer.Start();

        _cts = new CancellationTokenSource();
        var runner = new BuildRunner(project);
        runner.LineAdded += (time, text) => AppendLine(time, text);
        runner.StepChanged += (index, state) => UpdateStep(index, state);
        runner.CountsChanged += (warnings, errors) => CountsText.Text = $"{warnings} warnings, {errors} errors so far";

        BuildResult result;
        try
        {
            result = await runner.RunAsync(_cts.Token);
        }
        catch (Exception ex)
        {
            Log.Error("Builder: the run stopped unexpectedly", ex);
            result = new BuildResult { Ok = false, Message = $"The build stopped unexpectedly: {ex.Message}" };
        }

        _running = false;
        _elapsedTimer.Stop();
        _cursorTimer.Stop();
        RenderLog();

        ActiveRing.IsActive = false;
        ActiveRing.Visibility = Visibility.Collapsed;
        CancelButton.Content = Localization.T("builder.close");
        CancelButton.IsEnabled = true;
        _activeLogPath = result.LogPath;

        if (result.Ok)
        {
            ActiveState.Text = Localization.T("builder.built");
            ActiveState.Foreground = Success;
            AppendLine(DateTimeOffset.Now.ToString("HH:mm:ss"), $"{project.Name} {result.Version} is installed");
        }
        else
        {
            ActiveState.Text = result.Cancelled ? Localization.T("builder.cancelled") : Localization.T("builder.stopped");
            ActiveState.Foreground = result.Cancelled ? Muted : Critical;
        }

        Refresh();
    }

    private void RenderSteps()
    {
        StepsPanel.Children.Clear();
        _stepCircles.Clear();
        _stepIcons.Clear();
        _stepNumbers.Clear();
        _stepLabels.Clear();

        for (var i = 0; i < BuildRunner.StepNames.Length; i++)
        {
            if (i > 0)
            {
                StepsPanel.Children.Add(new Rectangle
                {
                    Width = 20,
                    Height = 1,
                    VerticalAlignment = VerticalAlignment.Center,
                    Fill = Muted
                });
            }

            var icon = new FontIcon
            {
                FontSize = Tokens.IconXs,
                Glyph = "\uE73E",
                Foreground = White,
                Visibility = Visibility.Collapsed
            };

            var number = new TextBlock
            {
                Text = (i + 1).ToString(),
                FontSize = Tokens.TypeCaptionSize,
                Foreground = Muted,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            var inner = new Grid();
            inner.Children.Add(icon);
            inner.Children.Add(number);

            var circle = new Border
            {
                Width = 18,
                Height = 18,
                CornerRadius = new CornerRadius(Tokens.RadiusChip),
                Background = new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(0, 0, 0, 0)),
                BorderThickness = new Thickness(1),
                BorderBrush = Muted,
                Child = inner
            };

            var label = new TextBlock
            {
                Text = BuildRunner.StepNames[i],
                FontSize = Tokens.TypeBodySize,
                Foreground = Muted,
                VerticalAlignment = VerticalAlignment.Center
            };

            var item = new StackPanel { Orientation = Orientation.Horizontal, Spacing = Tokens.SpaceS };
            item.Children.Add(circle);
            item.Children.Add(label);
            StepsPanel.Children.Add(item);

            _stepCircles.Add(circle);
            _stepIcons.Add(icon);
            _stepNumbers.Add(number);
            _stepLabels.Add(label);
        }
    }

    private void UpdateStep(int index, BuildStepState state)
    {
        if (index < 0 || index >= _stepCircles.Count) return;

        var circle = _stepCircles[index];
        var icon = _stepIcons[index];
        var number = _stepNumbers[index];
        var label = _stepLabels[index];

        // From the install on there is nothing safe to stop: the permission prompt and the copy
        // run in another process and finish either way.
        if (index == 4 && state == BuildStepState.Running) CancelButton.IsEnabled = false;

        icon.Visibility = Visibility.Collapsed;
        icon.Glyph = "\uE73E";
        number.Text = (index + 1).ToString();
        number.Visibility = Visibility.Visible;
        circle.BorderThickness = new Thickness(1);
        circle.BorderBrush = Muted;
        circle.Background = new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(0, 0, 0, 0));
        number.Foreground = Muted;
        label.Foreground = Muted;

        switch (state)
        {
            case BuildStepState.Running:
                circle.Background = Accent;
                circle.BorderBrush = Accent;
                number.Foreground = White;
                label.Foreground = Accent;
                break;

            case BuildStepState.Done:
                circle.Background = Success;
                circle.BorderBrush = Success;
                number.Visibility = Visibility.Collapsed;
                icon.Glyph = "\uE73E";
                icon.Visibility = Visibility.Visible;
                label.Foreground = new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(255, 32, 32, 32));
                break;

            case BuildStepState.Failed:
                circle.Background = Critical;
                circle.BorderBrush = Critical;
                number.Visibility = Visibility.Collapsed;
                icon.Visibility = Visibility.Visible;
                icon.Glyph = "\uE711";
                label.Foreground = Critical;
                break;

            case BuildStepState.Skipped:
                number.Text = "\u2013";
                break;

            default:
                break;
        }
    }

    private void AppendLine(string time, string text)
    {
        _log.Append(time).Append("  ").Append(text).Append('\n');
        RenderLog();

        try
        {
            LogScroll.UpdateLayout();
            LogScroll.ChangeView(null, LogScroll.ScrollableHeight, null, true);
        }
        catch (Exception)
        {
        }
    }

    private void RenderLog()
    {
        var cursor = _running && _cursorOn ? "\u258C" : "";
        LogText.Text = _log.Length == 0 && cursor.Length == 0 ? "" : _log + cursor;
    }

    private async Task ShowLogAsync(string path)
    {
        var text = "No log has been written for this app yet.";
        try
        {
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
            {
                text = File.ReadAllText(path);
            }
        }
        catch (Exception ex)
        {
            text = $"The log could not be read: {ex.Message}";
        }

        var body = new TextBlock
        {
            Text = text,
            FontFamily = new FontFamily("Consolas"),
            FontSize = Tokens.TypeBodySize,
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true
        };

        var scroll = new ScrollViewer
        {
            Content = body,
            Height = 420,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };

        var dialog = new ContentDialog
        {
            FlowDirection = Localization.Direction,
            Title = "Build log",
            Content = scroll,
            PrimaryButtonText = "Show the file",
            CloseButtonText = "Close",
            DefaultButton = ContentDialogButton.Close,
            RequestedTheme = ElementTheme.Dark,
            XamlRoot = XamlRoot
        };

        var answer = await dialog.ShowAsync();
        if (answer != ContentDialogResult.Primary) return;

        try
        {
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"/select,\"{path}\"",
                    UseShellExecute = true
                });
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Builder: Explorer could not be opened ({ex.Message})");
        }
    }

    private async Task ShowMessageAsync(string title, string message)
    {
        try
        {
            var dialog = new ContentDialog
            {
                FlowDirection = Localization.Direction,
                Title = title,
                Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
                CloseButtonText = "OK",
                RequestedTheme = ElementTheme.Dark,
            XamlRoot = XamlRoot
            };

            await dialog.ShowAsync();
        }
        catch (Exception ex)
        {
            Log.Warn($"Builder: could not show a message ({ex.Message})");
        }
    }
}

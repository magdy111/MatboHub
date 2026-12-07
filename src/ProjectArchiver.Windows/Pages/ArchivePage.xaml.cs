using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using ProjectArchiver.Core;
using ProjectArchiver.Services;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace ProjectArchiver.Pages;

public sealed partial class ArchivePage : Page
{
    private string? _project;
    private string? _destination;
    private ScanResult? _scan;
    private bool _running;
    private int _level;
    private bool _verify = true;

    public ArchivePage()
    {
        InitializeComponent();
        Words.Style(this);
        ApplyWords();
        SetLevel(0);
    }

    private void ApplyWords()
    {
        HeadTitle.Text = Words.T("brand");
        HeadSubtitle.Text = Words.T("subtitle");
        DropText.Text = Words.T("drop");
        BeforeHeading.Text = Words.T("beforeCopy");
        FilesLabel.Text = Words.T("files");
        MissingLabel.Text = Words.T("missing");
        NotUsedLabel.Text = Words.T("notUsed");
        SizeLabel.Text = Words.T("size");
        EstimateLabel.Text = Words.T("estimate");
        ChooseProjectButton.Content = Words.T("chooseProject");
        ChooseDestinationButton.Content = Words.T("chooseFolder");
        ProjectLabel.Text = Words.T("project");
        DestinationLabel.Text = Words.T("archiveFile");
        StartButton.Content = Words.T("startArchive");
        ProtectCheck.Content = Words.T("protect");
        VerifyCheck.Content = Words.T("verify");
        KeepMissNote.Text = Words.T("keepMissNote");
        FoundHeading.Text = Words.T("found");
        BetaText.Text = Words.T("beta");
        BetaLine.Text = Words.T("betaLine");
        CompLabel.Text = Words.T("comp");
        LevelStore.Content = Words.T("compStore");
        LevelBalanced.Content = Words.T("compBalanced");
        LevelSmallest.Content = Words.T("compSmallest");
        CompNote.Text = Words.T("compNote");
        PasswordInput.PlaceholderText = Words.T("password");
        PasswordNote.Text = Words.T("passwordNote");
        if (ProjectValue.Text.Length == 0) ProjectValue.Text = Words.T("notChosen");
        if (DestinationValue.Text.Length == 0) DestinationValue.Text = Words.T("notChosen");

        // The scan's own words are rebuilt in the new language rather than left behind.
        if (_scan != null) ShowScan(_scan);
    }

    private static void Own(object picker)
    {
        // A picker in an unpackaged app has to be told which window it belongs to, or it opens
        // behind everything with no parent.
        var handle = WinRT.Interop.WindowNative.GetWindowHandle(App.Shell!);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, handle);
    }

    // ---------- the drop target ----------

    private void DropZone_DragOver(object sender, DragEventArgs e)
    {
        if (_running) return;
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;

        e.AcceptedOperation = DataPackageOperation.Copy;
        e.DragUIOverride.Caption = Words.T("chooseProject");
        DropZone.Background = (Brush)Application.Current.Resources["AccentSoftBrush"];
    }

    private void DropZone_DragLeave(object sender, DragEventArgs e) => ResetDropZone();

    private void ResetDropZone() =>
        DropZone.Background = (Brush)Application.Current.Resources["GlassRowBrush"];

    private async void DropZone_Drop(object sender, DragEventArgs e)
    {
        ResetDropZone();
        if (_running) return;
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;

        try
        {
            var items = await e.DataView.GetStorageItemsAsync();
            var file = items.OfType<StorageFile>().FirstOrDefault();
            if (file == null) return;

            SetProject(file.Path);
            await ScanAsync();
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
            Core.AppLog.Warn("archive: the dropped file could not be read (" + ex.Message + ")");
        }
    }

    private async void DropZone_Tapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e)
    {
        if (_running) return;
        await PickProjectAsync();
    }

    // ---------- choosing ----------

    private async void ChooseProject_Click(object sender, RoutedEventArgs e)
    {
        if (_running) return;
        await PickProjectAsync();
    }

    private async Task PickProjectAsync()
    {
        try
        {
            var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.VideosLibrary };
            Own(picker);
            foreach (var extension in new[] { ".prproj", ".aep", ".aepx", ".drp" })
                picker.FileTypeFilter.Add(extension);

            var file = await picker.PickSingleFileAsync();
            if (file == null) return;

            SetProject(file.Path);
            await ScanAsync();
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
            Core.AppLog.Warn("archive: choosing the project failed (" + ex.Message + ")");
        }
    }

    private void SetProject(string path)
    {
        _project = path;
        ProjectValue.Text = path;
        BetaBadge.Visibility = Visibility.Visible;
        BetaLine.Visibility = Visibility.Visible;
    }

    private async void ChooseDestination_Click(object sender, RoutedEventArgs e)
    {
        if (_running) return;
        await PickDestinationAsync();
    }

    private async Task PickDestinationAsync()
    {
        try
        {
            var name = _project == null ? "Project" : Path.GetFileNameWithoutExtension(_project);
            var picker = new FileSavePicker
            {
                SuggestedFileName = name + ".pa.zip",
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
            };
            Own(picker);
            picker.FileTypeChoices.Add("Project Archive", new List<string> { ".zip" });

            var file = await picker.PickSaveFileAsync();
            if (file == null) return;

            _destination = file.Path;
            DestinationValue.Text = file.Path;
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
            Core.AppLog.Warn("archive: choosing the destination failed (" + ex.Message + ")");
        }
    }

    // ---------- compression and verify ----------

    private void Level_Click(object sender, RoutedEventArgs e)
    {
        var tag = (sender as FrameworkElement)?.Tag?.ToString() ?? "0";
        SetLevel(int.TryParse(tag, out var level) ? level : 0);
    }

    private void SetLevel(int level)
    {
        _level = level;
        var on = (Brush)Application.Current.Resources["AccentSoftBrush"];
        var off = new SolidColorBrush(Microsoft.UI.Colors.Transparent);

        LevelStore.IsChecked = level == 0;
        LevelBalanced.IsChecked = level == 6;
        LevelSmallest.IsChecked = level == 9;

        LevelStore.Background = level == 0 ? on : off;
        LevelBalanced.Background = level == 6 ? on : off;
        LevelSmallest.Background = level == 9 ? on : off;
    }

    private void Verify_Click(object sender, RoutedEventArgs e) => _verify = VerifyCheck.IsChecked == true;

    // ---------- the scan ----------

    private async Task ScanAsync()
    {
        try
        {
            StatusText.Text = Words.T("running");
            _scan = await ArchiveEngine.ScanAsync(_project!);
            ShowScan(_scan);
            StatusText.Text = Words.T("ready");
        }
        catch (ArchiveException ex)
        {
            _scan = null;
            ClearScan();
            StatusText.Text = Message(ex);
        }
        catch (Exception ex)
        {
            _scan = null;
            ClearScan();
            StatusText.Text = ex.Message;
        }
    }

    private void ShowScan(ScanResult scan)
    {
        FilesValue.Text = scan.Used.ToString();
        MissingValue.Text = scan.Missing.ToString();
        NotUsedValue.Text = scan.NotUsedKnown ? scan.NotUsed.ToString() : "—";
        SizeValue.Text = Bytes(scan.Bytes);
        EstimateValue.Text = Duration(scan.EstimateSeconds);

        // The two facts the old window showed and this one used to drop: clips whose path could
        // not be read, and media this build cannot read at all. Both are already in the scan.
        var notes = new List<string>();
        if (scan.Unreadable > 0) notes.Add(Words.T("unreadNote", scan.Unreadable));
        if (scan.Unsupported.Count > 0) notes.Add(Words.T("unsupportedNote", scan.Unsupported.Count));
        ScanNotes.Text = string.Join("\n", notes);
        ScanNotes.Visibility = notes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        FillFileList(scan);
        FileListScroll.Visibility = scan.Files.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// The list of what was found, the way the old window showed it: one line per file with
    /// whether it is there, so a missing clip is a line rather than only a number.
    /// </summary>
    private void FillFileList(ScanResult scan)
    {
        FileList.Children.Clear();
        FoundHeading.Visibility = scan.Files.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        const int most = 40;
        foreach (var file in scan.Files.Take(most))
        {
            var row = new Grid { ColumnSpacing = 12 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var name = new TextBlock
            {
                Text = file.Name,
                Style = (Style)Application.Current.Resources["CaptionText"],
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(name, 0);
            row.Children.Add(name);

            var mark = new TextBlock
            {
                Text = file.Missing ? Words.T("missing") : Words.T("present"),
                Style = (Style)Application.Current.Resources["CaptionText"],
                Foreground = (Brush)Application.Current.Resources[(file.Missing ? "DangerBrush" : "MutedBrush")],
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(mark, 1);
            row.Children.Add(mark);

            if (!file.Missing)
            {
                var size = new TextBlock
                {
                    Text = Bytes(file.Size),
                    Style = (Style)Application.Current.Resources["CaptionText"],
                    Foreground = (Brush)Application.Current.Resources["DimBrush"],
                    VerticalAlignment = VerticalAlignment.Center,
                };
                Grid.SetColumn(size, 2);
                row.Children.Add(size);
            }

            FileList.Children.Add(row);
        }

        if (scan.Files.Count > most)
        {
            FileList.Children.Add(new TextBlock
            {
                Text = Words.T("moreFiles", scan.Files.Count - most),
                Style = (Style)Application.Current.Resources["CaptionText"],
                Foreground = (Brush)Application.Current.Resources["DimBrush"],
            });
        }
    }

    private void ClearScan()
    {
        FilesValue.Text = "—";
        MissingValue.Text = "—";
        NotUsedValue.Text = "—";
        SizeValue.Text = "—";
        EstimateValue.Text = "—";
        FileList.Children.Clear();
        FoundHeading.Visibility = Visibility.Collapsed;
        FileListScroll.Visibility = Visibility.Collapsed;
        ScanNotes.Visibility = Visibility.Collapsed;
    }

    private static string Bytes(long bytes)
    {
        if (bytes >= 1_000_000_000) return (bytes / 1_000_000_000.0).ToString("0.0") + " GB";
        if (bytes >= 1_000_000) return (bytes / 1_000_000.0).ToString("0.0") + " MB";
        if (bytes >= 1_000) return (bytes / 1_000.0).ToString("0") + " KB";
        return bytes + " B";
    }

    private static string Duration(int seconds)
    {
        // The units are words, not Latin letters: "0s" in an Arabic sentence reads as a leftover.
        var s = Words.T("unitSeconds");
        var m = Words.T("unitMinutes");
        var h = Words.T("unitHours");

        if (seconds < 60) return seconds + " " + s;
        if (seconds < 3600) return (seconds / 60) + " " + m;
        return (seconds / 3600) + " " + h + " " + (seconds % 3600 / 60) + " " + m;
    }

    private void Protect_Click(object sender, RoutedEventArgs e)
    {
        var on = ProtectCheck.IsChecked == true;
        PasswordInput.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        PasswordNote.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------- the run ----------

    private async void Start_Click(object sender, RoutedEventArgs e)
    {
        if (_running) return;
        if (_project == null) { StatusText.Text = Words.T("nothingToDo"); return; }

        // A password is never written to the log, never kept in settings and never sent anywhere:
        // it exists for as long as this run does.
        var password = ProtectCheck.IsChecked == true ? PasswordInput.Password : null;
        if (ProtectCheck.IsChecked == true && string.IsNullOrEmpty(password))
        {
            StatusText.Text = Words.T("passwordEmpty");
            PasswordInput.Focus(FocusState.Programmatic);
            return;
        }
        if (_destination == null)
        {
            await PickDestinationAsync();
            if (_destination == null) return;
        }

        _running = true;
        StartButton.IsEnabled = false;
        ChooseProjectButton.IsEnabled = false;
        ChooseDestinationButton.IsEnabled = false;
        Bar.Visibility = Visibility.Visible;
        Bar.Value = 0;
        StatusText.Text = Words.T("running");

        var level = _level;
        var verify = _verify;
        var trace = new RunTrace();
        IProgress<ProgressEvent> progress = new Progress<ProgressEvent>(p =>
        {
            if (p.Total > 0) Bar.Value = p.Index * 100.0 / p.Total;
            StatusText.Text = p.Index + " / " + p.Total;
        });

        try
        {
            var project = _project;
            var destination = _destination;
            var result = await Task.Run(() => password == null
                ? ArchiveEngine.ArchiveAsync(project, destination, level, verify, progress.Report, trace)
                : ArchiveEngine.ArchiveProtectedAsync(project, destination, password, level, verify, progress.Report, trace));

            Bar.Value = 100;
            var verified = verify && result.Verified?.Ok == true ? (Words.Rtl ? "تم التحقق." : "Verified.") : "";
            StatusText.Text = string.Format(
                Words.Rtl ? "تم: {0} ملفاً، {1}. {2}" : "Done: {0} files, {1}. {2}",
                result.Files, Bytes(result.Bytes), verified);

            AppLog.Report(trace);
            Notify.Done(result.Files, Bytes(result.Bytes));
        }
        catch (ArchiveException ex)
        {
            StatusText.Text = Message(ex);
            AppLog.Report(trace, ex);
            Notify.Failed(Message(ex));
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
            AppLog.Report(trace, new ArchiveException("ERR", ex.Message));
            Notify.Failed(ex.Message);
        }
        finally
        {
            _running = false;
            StartButton.IsEnabled = true;
            ChooseProjectButton.IsEnabled = true;
            ChooseDestinationButton.IsEnabled = true;
            PasswordInput.Password = "";
        }
    }

    private string Message(ArchiveException ex)
    {
        var arabic = Words.Rtl;
        switch (ex.Code)
        {
            case "NO_SPACE":
                return arabic
                    ? "لا توجد مساحة كافية في مجلد الحفظ."
                    : "There is not enough space in that folder.";
            case "UNKNOWN_FORMAT":
                return arabic ? "هذا الملف ليس مشروع مونتاج يعرفه التطبيق." : "That file is not a project this app knows.";
            default:
                return ex.Message;
        }
    }

    /// <summary>
    /// Puts the page in the state a run would leave it in, for the capture pass only: a real scan
    /// of a real file, so the picture shows the page with its numbers and its file list rather
    /// than three dashes.
    /// </summary>
    public async Task CaptureLoadAsync(string projectPath)
    {
        SetProject(projectPath);
        await ScanAsync();
    }
}

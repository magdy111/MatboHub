using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ProjectArchiver.Core;
using ProjectArchiver.Services;
using Windows.Storage.Pickers;

namespace ProjectArchiver.Pages;

public sealed partial class ArchivePage : Page
{
    private string? _project;
    private string? _destination;
    private ScanResult? _scan;
    private bool _running;

    public ArchivePage()
    {
        InitializeComponent();
        Words.Style(this);
        ApplyWords();
    }

    private void ApplyWords()
    {
        HeadTitle.Text = Words.T("brand");
        HeadSubtitle.Text = Words.T("subtitle");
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
        PasswordInput.PlaceholderText = Words.T("password");
        PasswordNote.Text = Words.T("passwordNote");
        if (ProjectValue.Text.Length == 0) ProjectValue.Text = Words.T("notChosen");
        if (DestinationValue.Text.Length == 0) DestinationValue.Text = Words.T("notChosen");
    }

    private static void Own(object picker)
    {
        // A picker in an unpackaged app has to be told which window it belongs to, or it opens
        // behind everything with no parent.
        var handle = WinRT.Interop.WindowNative.GetWindowHandle(App.Shell!);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, handle);
    }

    private async void ChooseProject_Click(object sender, RoutedEventArgs e)
    {
        if (_running) return;
        try
        {
            var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.VideosLibrary };
            Own(picker);
            foreach (var extension in new[] { ".prproj", ".aep", ".aepx", ".drp" })
                picker.FileTypeFilter.Add(extension);

            var file = await picker.PickSingleFileAsync();
            if (file == null) return;

            _project = file.Path;
            ProjectValue.Text = file.Path;
            await ScanAsync();
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
            Core.AppLog.Warn("archive: choosing the project failed (" + ex.Message + ")");
        }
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
            StatusText.Text = ex.Code == "UNKNOWN_FORMAT"
                ? (Words.Rtl ? "هذا الملف ليس مشروع مونتاج يعرفه التطبيق." : "That file is not a project this app knows.")
                : ex.Message;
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
    }

    private void ClearScan()
    {
        FilesValue.Text = "—";
        MissingValue.Text = "—";
        NotUsedValue.Text = "—";
        SizeValue.Text = "—";
        EstimateValue.Text = "—";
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
        if (seconds < 60) return seconds + "s";
        if (seconds < 3600) return (seconds / 60) + "m";
        return (seconds / 3600) + "h " + (seconds % 3600 / 60) + "m";
    }

    private void Protect_Click(object sender, RoutedEventArgs e)
    {
        var on = ProtectCheck.IsChecked == true;
        PasswordInput.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        PasswordNote.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
    }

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
                ? ArchiveEngine.ArchiveAsync(project, destination, 0, true, progress.Report, trace)
                : ArchiveEngine.ArchiveProtectedAsync(project, destination, password, 0, true, progress.Report, trace));

            Bar.Value = 100;
            var verified = result.Verified?.Ok == true ? (Words.Rtl ? "تم التحقق." : "Verified.") : "";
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
}

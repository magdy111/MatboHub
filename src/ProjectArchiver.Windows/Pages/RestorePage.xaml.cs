using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ProjectArchiver.Core;
using ProjectArchiver.Services;
using Windows.Storage.Pickers;

namespace ProjectArchiver.Pages;

public sealed partial class RestorePage : Page
{
    private string? _archive;
    private string? _folder;
    private bool _running;
    private string? _restored;
    private string? _restoredKind;
    private string? _restoredApp;
    private string? _password;

    public RestorePage()
    {
        InitializeComponent();
        Words.Style(this);
        ApplyWords();
        LoadRecent();
    }

    private void ApplyWords()
    {
        HeadTitle.Text = Words.T("restore");
        HeadSubtitle.Text = Words.T("subtitle");
        RecentHeading.Text = Words.T("recent");
        ChooseArchiveButton.Content = Words.T("chooseArchive");
        ChooseFolderButton.Content = Words.T("chooseFolder");
        ArchiveLabel.Text = Words.T("archiveFile");
        FolderLabel.Text = Words.T("folder");
        NoteText.Text = Words.T("keepOriginal");
        StartButton.Content = Words.T("startRestore");
        OpenButton.Content = Words.Rtl ? "افتح المشروع" : "Open the project";
        CheckButton.Content = Words.Rtl ? "تحقق من الأرشيف" : "Check the archive";
        if (ArchiveValue.Text.Length == 0) ArchiveValue.Text = Words.T("notChosen");
        if (FolderValue.Text.Length == 0) FolderValue.Text = Words.T("notChosen");
    }

    private static void Own(object picker)
    {
        var handle = WinRT.Interop.WindowNative.GetWindowHandle(App.Shell!);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, handle);
    }

    /// <summary>
    /// The archives this app has seen before, newest first, read from the same settings.json the
    /// Electron build writes, so his list carries over.
    /// </summary>
    private void LoadRecent()
    {
        ArchiveList.Children.Clear();

        var settings = AppLog.CurrentSettings();
        var files = (settings.RecentArchives ?? new List<string>())
            .Where(f => !string.IsNullOrWhiteSpace(f) && File.Exists(f))
            .Take(8)
            .ToList();

        if (files.Count == 0)
        {
            ArchiveList.Children.Add(new TextBlock
            {
                Text = Words.T("notChosen"),
                Style = (Style)Application.Current.Resources["CaptionText"],
            });
            return;
        }

        foreach (var path in files)
        {
            var button = new Button
            {
                Style = (Style)Application.Current.Resources["SecondaryButtonStyle"],
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Content = Path.GetFileName(path) + "   ·   " + Path.GetDirectoryName(path),
            };
            button.Click += (_, _) =>
            {
                _archive = path;
                _password = null;
                ArchiveValue.Text = path;
            };
            ArchiveList.Children.Add(button);
        }
    }

    private async void ChooseArchive_Click(object sender, RoutedEventArgs e)
    {
        if (_running) return;
        try
        {
            var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
            Own(picker);
            picker.FileTypeFilter.Add(".zip");

            var file = await picker.PickSingleFileAsync();
            if (file == null) return;

            _archive = file.Path;
            _password = null;
            ArchiveValue.Text = file.Path;
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
            AppLog.Warn("restore: choosing the archive failed (" + ex.Message + ")");
        }
    }

    private async void ChooseFolder_Click(object sender, RoutedEventArgs e)
    {
        if (_running) return;
        await PickFolderAsync();
    }

    private async Task PickFolderAsync()
    {
        try
        {
            var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
            Own(picker);
            picker.FileTypeFilter.Add("*");

            var folder = await picker.PickSingleFolderAsync();
            if (folder == null) return;

            _folder = folder.Path;
            FolderValue.Text = folder.Path;
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
            AppLog.Warn("restore: choosing the folder failed (" + ex.Message + ")");
        }
    }

    /// <summary>
    /// The password for an encrypted archive. It is asked for once, kept in memory for this page
    /// only, and never written to the log or to settings.
    /// </summary>
    private async Task<bool> EnsurePasswordAsync()
    {
        if (_archive == null) return false;
        if (!EncryptedArchive.IsEncrypted(_archive)) return true;
        if (!string.IsNullOrEmpty(_password)) return true;

        var box = new PasswordBox { PlaceholderText = Words.T("password"), MinWidth = 260 };
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = Words.T("passwordPrompt"),
            Content = box,
            PrimaryButtonText = Words.Rtl ? "افتح" : "Open",
            CloseButtonText = Words.Rtl ? "إلغاء" : "Cancel",
            DefaultButton = ContentDialogButton.Primary,
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return false;
        if (string.IsNullOrEmpty(box.Password)) return false;

        _password = box.Password;
        return true;
    }

    private async void Start_Click(object sender, RoutedEventArgs e)
    {
        if (_running) return;
        if (_archive == null) { StatusText.Text = Words.T("nothingToDo"); return; }
        if (_folder == null)
        {
            await PickFolderAsync();
            if (_folder == null) return;
        }
        if (!await EnsurePasswordAsync()) return;

        _running = true;
        StartButton.IsEnabled = false;
        ChooseArchiveButton.IsEnabled = false;
        ChooseFolderButton.IsEnabled = false;
        Bar.Visibility = Visibility.Visible;
        Bar.Value = 0;
        StatusText.Text = Words.T("running");

        try
        {
            var result = await RunAsync("ask");

            if (result.Status == "conflicts")
            {
                var choice = await AskAboutConflictsAsync(result.Conflicts.Count);
                if (choice == null)
                {
                    StatusText.Text = Words.T("conflicts");
                    return;
                }
                result = await RunAsync(choice);
            }

            Bar.Value = 100;
            StatusText.Text = string.Format(
                Words.Rtl ? "تم: {0} ملفاً. المجلد: {1}" : "Done: {0} files. Folder: {1}",
                result.Written, result.MediaFolder);
            Remember();
            Notify.Restored(result.Written, result.MediaFolder ?? "");

            // The restored project is the thing he actually wants to open next.
            _restored = result.Project;
            _restoredKind = result.Kind;
            _restoredApp = result.App;
            OpenButton.Visibility = _restored != null ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (ArchiveException ex)
        {
            StatusText.Text = ex.Code switch
            {
                "NO_SPACE" => Words.Rtl ? "لا توجد مساحة كافية في ذلك المجلد." : "There is not enough space in that folder.",
                "PASSWORD_WRONG" => Words.T("passwordWrong"),
                "PASSWORD_REQUIRED" => Words.T("passwordPrompt"),
                _ => ex.Message,
            };
            if (ex.Code == "PASSWORD_WRONG") _password = null;
            Notify.Failed(StatusText.Text);
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
            Notify.Failed(ex.Message);
        }
        finally
        {
            _running = false;
            StartButton.IsEnabled = true;
            ChooseArchiveButton.IsEnabled = true;
            ChooseFolderButton.IsEnabled = true;
        }
    }

    private async Task<RestoreResult> RunAsync(string policy)
    {
        var trace = new RunTrace();
        IProgress<ProgressEvent> progress = new Progress<ProgressEvent>(p =>
        {
            if (p.Total > 0) Bar.Value = p.Index * 100.0 / p.Total;
            StatusText.Text = p.Index + " / " + p.Total;
        });

        var archive = _archive!;
        var folder = _folder!;
        var password = _password;
        var result = await Task.Run(() => ArchiveEngine.RestoreAsync(
            archive, folder, policy, progress.Report, trace, default, password));

        if (result.Status == "conflicts") AppLog.Info("restore: waiting for the conflict answer");
        else AppLog.Report(trace);

        return result;
    }

    private async Task<string?> AskAboutConflictsAsync(int count)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = Words.Rtl ? "ملفات موجودة بالفعل" : "Files already there",
            Content = Words.T("conflicts") + "\n\n" + count,
            PrimaryButtonText = Words.T("conflictKeepBoth"),
            SecondaryButtonText = Words.T("conflictReplace"),
            CloseButtonText = Words.Rtl ? "إلغاء" : "Cancel",
            DefaultButton = ContentDialogButton.Primary,
        };

        var answer = await dialog.ShowAsync();
        return answer switch
        {
            ContentDialogResult.Primary => "keep-both",
            ContentDialogResult.Secondary => "replace",
            _ => null,
        };
    }

    private async void Open_Click(object sender, RoutedEventArgs e)
    {
        if (_restored == null) return;
        await Host.OpenAsync(XamlRoot, _restored, _restoredKind ?? "", _restoredApp ?? "");
    }

    /// <summary>
    /// The deep check: every byte in the archive hashed against the manifest. It is the same work
    /// a run does after writing, pointed at an archive he already has, because a copy that sat on
    /// a drive for a year is exactly the copy he needs to be sure of.
    /// </summary>
    private async void Check_Click(object sender, RoutedEventArgs e)
    {
        if (_running) return;
        if (_archive == null) { CheckResult.Text = Words.T("nothingToDo"); return; }

        if (!await EnsurePasswordAsync()) return;

        _running = true;
        CheckButton.IsEnabled = false;
        CheckResult.Text = Words.T("running");

        try
        {
            var path = _archive;
            var password = _password;
            var manifest = await Task.Run(() => ArchiveEngine.ReadManifestAsync(path, default, password));
            var verify = await Task.Run(() => ArchiveEngine.VerifyAsync(path, null, default, password));

            var bytes = manifest.Media.Sum(m => m.Size);
            CheckResult.Text = verify.Ok
                ? string.Format(
                    Words.Rtl
                        ? "سليم: {0} ملفاً، {1}، وكل بصمة تطابق. المشروع: {2}"
                        : "Intact: {0} files, {1}, every hash matches. Project: {2}",
                    manifest.Media.Count, Sizes.Of(bytes), manifest.Project)
                : string.Format(
                    Words.Rtl
                        ? "تالف: {0} عنصراً لا يطابق بصمته."
                        : "Damaged: {0} entries do not match their hash.",
                    verify.Bad.Count);

            AppLog.Info("check: " + (verify.Ok ? "clean" : "failed " + verify.Bad.Count));
        }
        catch (ArchiveException ex)
        {
            CheckResult.Text = ex.Code switch
            {
                "NOT_AN_ARCHIVE" => Words.Rtl ? "هذا الملف ليس أرشيفاً من هذا التطبيق." : "That file is not an archive from this app.",
                "PASSWORD_WRONG" => Words.T("passwordWrong"),
                _ => ex.Message,
            };
            if (ex.Code == "PASSWORD_WRONG") _password = null;
        }
        catch (Exception ex)
        {
            CheckResult.Text = ex.Message;
        }
        finally
        {
            _running = false;
            CheckButton.IsEnabled = true;
        }
    }

    /// <summary>Keeps the archive at the top of his list, the way the Electron build does.</summary>
    private void Remember()
    {
        try
        {
            if (_archive == null) return;
            AppLog.SetSettings(s =>
            {
                var list = s.RecentArchives ?? new List<string>();
                list.RemoveAll(x => string.Equals(x, _archive, StringComparison.OrdinalIgnoreCase));
                list.Insert(0, _archive);
                s.RecentArchives = list.Take(20).ToList();
                s.LastArchiveDir = Path.GetDirectoryName(_archive);
            });
            LoadRecent();
        }
        catch (Exception ex)
        {
            AppLog.Warn("restore: could not save the archive list (" + ex.Message + ")");
        }
    }
}

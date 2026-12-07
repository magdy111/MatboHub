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
        CheckHint.Text = Words.T("checkHint");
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

        // The archive that is chosen right now is in the list even when it has never been restored:
        // a card that says there are no archives above a chosen archive is two stories at once.
        if (_archive != null && File.Exists(_archive) &&
            !files.Any(f => string.Equals(f, _archive, StringComparison.OrdinalIgnoreCase)))
        {
            files.Insert(0, _archive);
        }

        if (files.Count == 0)
        {
            ArchiveList.Children.Add(new TextBlock
            {
                Text = Words.T("archNone"),
                Style = (Style)Application.Current.Resources["CaptionText"],
                TextWrapping = TextWrapping.Wrap,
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
            button.Click += async (_, _) => await SelectArchiveAsync(path);
            ArchiveList.Children.Add(button);
        }
    }

    /// <summary>
    /// One place that an archive gets chosen, from the list or from the picker, so the summary
    /// line is read every time and never goes stale beside a new archive.
    /// </summary>
    private async Task SelectArchiveAsync(string path)
    {
        _archive = path;
        _password = null;
        ArchiveValue.Text = path;
        OpenButton.Visibility = Visibility.Collapsed;
        LoadRecent();
        await LoadArchiveInfoAsync(path);
    }

    /// <summary>
    /// What is inside the archive, in the same line the old window showed: the project it
    /// carries, how many files, and how big. An encrypted archive is not opened to find that out;
    /// it says so instead, because the password is asked for at restore time and nowhere else.
    /// </summary>
    private async Task LoadArchiveInfoAsync(string path)
    {
        try
        {
            if (EncryptedArchive.IsEncrypted(path))
            {
                ArchiveInfo.Text = Words.T("encryptedNote");
                ArchiveInfo.Visibility = Visibility.Visible;
                return;
            }

            var manifest = await Task.Run(() => ArchiveEngine.ReadManifestAsync(path));
            var bytes = manifest.Media.Sum(m => m.Size);
            var name = Path.GetFileNameWithoutExtension(manifest.Project);
            var count = manifest.Media.Count + " " + Words.T("filesCount");
            var size = Bytes(bytes);

            // Each part is isolated and the line is marked right-to-left, so Arabic keeps the order
            // it is meant to be read in. Without that the line is laid out left-to-right because it
            // starts with a Latin project name, and the numbers and the Arabic word interleave.
            ArchiveInfo.Text = Words.Rtl
                ? "\u200F" + Isolate(name) + "  ·  " + Isolate(count) + "  ·  " + Isolate(size)
                : name + "  ·  " + count + "  ·  " + size;
            ArchiveInfo.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            ArchiveInfo.Text = Words.T("archiveBad");
            ArchiveInfo.Visibility = Visibility.Visible;
            AppLog.Warn("restore: the archive could not be read for its summary (" + ex.Message + ")");
        }
    }

    /// <summary>Wraps one part of a mixed line so the layout keeps it together as a unit.</summary>
    private static string Isolate(string text) => "\u2068" + text + "\u2069";

    private static string Bytes(long bytes)
    {
        if (bytes >= 1_000_000_000) return (bytes / 1_000_000_000.0).ToString("0.0") + " GB";
        if (bytes >= 1_000_000) return (bytes / 1_000_000.0).ToString("0.0") + " MB";
        if (bytes >= 1_000) return (bytes / 1_000.0).ToString("0") + " KB";
        return bytes + " B";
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

            await SelectArchiveAsync(file.Path);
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

            // Files the engine could not follow are named as a count, the way the old window
            // named them, instead of vanishing into the report.
            if (result.NotFollowed.Count > 0)
            {
                NotFollowedNote.Text = Words.T("notFollowedNote", result.NotFollowed.Count);
                NotFollowedNote.Visibility = Visibility.Visible;
            }
            else
            {
                NotFollowedNote.Visibility = Visibility.Collapsed;
            }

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

    /// <summary>
    /// Puts the page in the state a real restore would leave it in, for the capture pass only:
    /// an archive chosen and a folder beside it, so the picture shows the summary line and the
    /// buttons in their working state rather than the empty one.
    /// </summary>
    public async Task CaptureLoadAsync(string archivePath, string folderPath)
    {
        await SelectArchiveAsync(archivePath);
        _folder = folderPath;
        FolderValue.Text = folderPath;
    }
}

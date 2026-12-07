using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ProjectArchiver.Core;

namespace ProjectArchiver.Services;

/// <summary>
/// Opening a restored project in the program that owns it.
///
/// The warning is real but it is not a version comparison the app can make: Windows does not tell
/// us which version of Premiere, After Effects or Resolve is installed, and reading it out of the
/// registry per app would be guesswork that breaks on the next release. What the app does know is
/// what the project file itself says it is (PremiereData 45, a Resolve project format number), so
/// it says that, names the program the file belongs to, and lets him decide. That is the honest
/// version of the warning rather than a confident one that might be wrong.
/// </summary>
public static class Host
{
    public static string VersionOf(string kind, string path)
    {
        try { return Formats.VersionOf(kind, File.ReadAllBytes(path)); }
        catch { return "unknown"; }
    }

    public static async Task OpenAsync(XamlRoot root, string projectPath, string kind, string app)
    {
        var version = VersionOf(kind, projectPath);

        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = Words.Rtl ? "افتح المشروع؟" : "Open the project?",
            Content = string.Format(
                Words.Rtl
                    ? "سيفتح {0} الملف:\n{1}\n\nنسخة المشروع من الملف: {2}\n\nلو كان {0} المثبَّت أقدم من هذه النسخة فقد يرفض الملف أو يحوّله. الأصل محفوظ في مجلد Original كما هو."
                    : "{0} will open:\n{1}\n\nThe project file says it is: {2}\n\nIf the installed {0} is older than that, it may refuse the file or convert it. The untouched original is still in the Original folder.",
                app, projectPath, version),
            PrimaryButtonText = Words.Rtl ? "افتح" : "Open",
            CloseButtonText = Words.Rtl ? "إلغاء" : "Cancel",
            DefaultButton = ContentDialogButton.Primary,
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        try
        {
            Process.Start(new ProcessStartInfo(projectPath) { UseShellExecute = true });
            AppLog.Info("open: asked the system to open the restored project");
        }
        catch (Exception ex)
        {
            AppLog.Warn("open: the system could not open it (" + ex.Message + ")");
        }
    }
}

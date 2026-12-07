using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ProjectArchiver.Core;
using ProjectArchiver.Services;

namespace ProjectArchiver.Pages;

public sealed partial class SettingsPage : Page
{
    private bool _loading;

    public SettingsPage()
    {
        InitializeComponent();
        Words.Style(this);
        ApplyWords();

        _loading = true;
        var settings = AppLog.CurrentSettings();
        LogToggle.IsOn = settings.Log;
        ReportToggle.IsOn = settings.AutoReport;
        _loading = false;
    }

    private void ApplyWords()
    {
        HeadTitle.Text = Words.T("settings");
        LogToggle.Header = Words.T("log");
        ReportToggle.Header = Words.T("autoReport");
        AboutHeading.Text = Words.T("about");
        AboutText.Text = Words.Rtl
            ? "أرشيف المشاريع يأخذ المشروع مع الوسائط التي يستخدمها فقط، ويعيده إلى مجلد جديد عند الحاجة، دون أن يمسّ الأصل."
            : "Project Archiver takes a project with the media it uses, and puts it back together in a new folder when it is needed, without touching the original.";
        VersionText.Text = Words.T("version") + " " + App.Version;
        WhereText.Text = AppLog.DataDirectory;
    }

    private void Log_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        AppLog.SetSettings(s => s.Log = LogToggle.IsOn);
        AppLog.Info("settings: log " + (LogToggle.IsOn ? "on" : "off"));
    }

    private void Report_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        AppLog.SetSettings(s => s.AutoReport = ReportToggle.IsOn);
        AppLog.Info("settings: auto report " + (ReportToggle.IsOn ? "on" : "off"));
    }
}

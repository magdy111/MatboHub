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
        AboutText.Text = Words.T("aboutBlurb");
        FormatsHeading.Text = Words.T("aboutFormats");
        FormatsText.Text = string.Join("\n\n", new[]
        {
            Words.T("vPrproj"),
            Words.T("vAep"),
            Words.T("vAepx"),
            Words.T("vDrp"),
        });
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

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

        FormatsList.Children.Clear();
        foreach (var key in new[] { "vPrproj", "vAep", "vAepx", "vDrp" })
        {
            FormatsList.Children.Add(new TextBlock
            {
                Text = Words.T(key),
                Style = (Style)Application.Current.Resources["CaptionText"],
                TextWrapping = TextWrapping.Wrap,
            });
        }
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

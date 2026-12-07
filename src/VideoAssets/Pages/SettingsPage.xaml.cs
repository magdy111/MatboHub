using System;
using System.Diagnostics;
using System.IO;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using VideoAssets.Services;

namespace VideoAssets.Pages;

public sealed partial class SettingsPage : Page, IPageRefresh
{
    public SettingsPage()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            Loc.Apply(this);
            Refresh();
        };
    }

    public void Refresh()
    {
        try
        {
            var index = Workspace.Current;

            ProjectName.Text = index?.Name ?? Loc.T("No project open");
            ProjectFolder.Text = index?.Folder ?? "";

            var size = ThumbService.CacheSize();
            CacheText.Text = size == 0
                ? Loc.T("No pictures cached yet. They are made the first time a clip is shown.")
                : Loc.F("{0} MB of clip pictures in {1}", (size / (1024.0 * 1024.0)).ToString("0.0"), ThumbService.CacheDirectory);

            VersionText.Text = "Video Assets " + Version();
            DataText.Text = Loc.F("Everything it remembers lives in {0}", Log.DataDirectory);
        }
        catch (Exception ex)
        {
            Log.Error("Settings: the page could not be filled", ex);
        }
    }

    private static string Version()
    {
        try
        {
            return typeof(SettingsPage).Assembly.GetName().Version?.ToString(3) ?? "0.1.0";
        }
        catch (Exception)
        {
            return "0.1.0";
        }
    }

    private async void Rescan_Click(object sender, RoutedEventArgs e)
    {
        Log.Info("Settings: read the folder again");
        await Workspace.RescanAsync();
        Refresh();
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        Log.Info("Settings: open the folder");
        var folder = Workspace.Current?.Folder;
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return;
        Open(folder);
    }

    private async void Remove_Click(object sender, RoutedEventArgs e)
    {
        Log.Info("Settings: remove the project");
        var id = Workspace.CurrentId;
        if (string.IsNullOrEmpty(id)) return;

        var removed = await Workspace.RemoveConfirmedAsync(id, async project =>
        {
            var dialog = new ContentDialog
            {
                Title = Loc.T("Remove this project from the list?"),
                Content = Loc.F("\"{0}\" leaves the list. Its index file stays on the disk, so its notes and favourites are still there if you point the app at that folder again.",
                    string.IsNullOrWhiteSpace(project?.Name) ? Loc.T("this project") : project!.Name),
                PrimaryButtonText = Loc.T("Remove"),
                CloseButtonText = Loc.T("Keep it"),
                DefaultButton = ContentDialogButton.Close,
                FlowDirection = Loc.Direction,
                XamlRoot = XamlRoot
            };
            return await dialog.ShowAsync() == ContentDialogResult.Primary;
        });

        if (!removed) return;
        Workspace.SetStatus(Loc.T("Removed from the list. Its notes and favourites are kept."));
        Refresh();
        App.Main?.ShowScene("");
    }

    private void ClearCache_Click(object sender, RoutedEventArgs e)
    {
        Log.Info("Settings: clear the pictures");
        ThumbService.ClearCache();
        Refresh();
    }

    private void OpenData_Click(object sender, RoutedEventArgs e)
    {
        Log.Info("Settings: open the app folder");
        Directory.CreateDirectory(Log.DataDirectory);
        Open(Log.DataDirectory);
    }

    private void OpenLog_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(Log.LogDirectory);
        Open(Log.LogDirectory);
    }

    private static void Open(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = "explorer.exe", Arguments = "\"" + path + "\"", UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Warn($"Settings: {path} could not be opened ({ex.Message})");
        }
    }
}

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
        Loaded += (_, _) => Refresh();
    }

    public void Refresh()
    {
        try
        {
            var index = Workspace.Current;

            ProjectName.Text = index?.Name ?? "No project open";
            ProjectFolder.Text = index?.Folder ?? "";

            var size = ThumbService.CacheSize();
            CacheText.Text = size == 0
                ? "No pictures cached yet. They are made the first time a clip is shown."
                : $"{size / (1024.0 * 1024.0):0.0} MB of clip pictures in {ThumbService.CacheDirectory}";

            VersionText.Text = "Video Assets " + Version();
            DataText.Text = "Everything it remembers lives in " + Log.DataDirectory +
                            ". Its log is written in " + Log.LogDirectory + ", the folder every app in the Hub shares.";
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
        await Workspace.RescanAsync();
        Refresh();
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        var folder = Workspace.Current?.Folder;
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return;
        Open(folder);
    }

    private async void Remove_Click(object sender, RoutedEventArgs e)
    {
        var id = Workspace.CurrentId;
        if (string.IsNullOrEmpty(id)) return;

        var removed = await Workspace.RemoveConfirmedAsync(id, async project =>
        {
            var dialog = new ContentDialog
            {
                Title = "Remove this project from the list?",
                Content = "\"" + (project?.Name ?? "This project") + "\" leaves the list. Its index file stays on the disk, "
                        + "so its notes and favourites are still there if you point the app at that folder again.",
                PrimaryButtonText = "Remove",
                CloseButtonText = "Keep it",
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = XamlRoot
            };
            return await dialog.ShowAsync() == ContentDialogResult.Primary;
        });

        if (!removed) return;
        Workspace.SetStatus("Removed from the list. Its notes and favourites are kept.");
        Refresh();
        App.Main?.ShowScene("");
    }

    private void ClearCache_Click(object sender, RoutedEventArgs e)
    {
        ThumbService.ClearCache();
        Refresh();
    }

    private void OpenData_Click(object sender, RoutedEventArgs e)
    {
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

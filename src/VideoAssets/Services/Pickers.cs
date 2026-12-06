using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace VideoAssets.Services;

/// <summary>The two dialogs the app needs, pointed at the window they belong to.</summary>
public static class Pickers
{
    public static async Task<string?> FolderAsync(Window window)
    {
        try
        {
            var picker = new FolderPicker();
            picker.FileTypeFilter.Add("*");
            picker.SuggestedStartLocation = PickerLocationId.VideosLibrary;

            var handle = WinRT.Interop.WindowNative.GetWindowHandle(window);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, handle);

            var folder = await picker.PickSingleFolderAsync();
            return folder?.Path;
        }
        catch (Exception ex)
        {
            Log.Error("Pickers: the folder dialog failed", ex);
            return null;
        }
    }

    public static async Task<string?> SaveTextAsync(Window window, string suggestedName, string content)
    {
        try
        {
            var picker = new FileSavePicker { SuggestedFileName = suggestedName };
            picker.FileTypeChoices.Add(Loc.T("Text file"), new List<string> { ".txt" });
            picker.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;

            var handle = WinRT.Interop.WindowNative.GetWindowHandle(window);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, handle);

            var file = await picker.PickSaveFileAsync();
            if (file is null) return null;

            await FileIO.WriteTextAsync(file, content);
            Log.Info($"Pickers: wrote {Path.GetFileName(file.Path)}");
            return file.Path;
        }
        catch (Exception ex)
        {
            Log.Error("Pickers: the save dialog failed", ex);
            return null;
        }
    }
}

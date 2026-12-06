using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace Transfer.Services;

/// <summary>
/// The two things Windows can ask for, each with its own dialog: files, or a folder. Windows has
/// no dialog that returns both in one go, so the button offers the two as two items instead of
/// pretending one dialog does it.
/// </summary>
public static class Picker
{
    static void Own(object picker, IntPtr hwnd) => WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);

    public static async Task<IReadOnlyList<string>> FilesAsync(IntPtr hwnd, string startIn)
    {
        var p = new FileOpenPicker { ViewMode = PickerViewMode.List, SuggestedStartLocation = PickerLocationId.Downloads };
        p.FileTypeFilter.Add("*");
        Own(p, hwnd);
        var files = await p.PickMultipleFilesAsync();
        var paths = new List<string>();
        if (files != null) foreach (var f in files) paths.Add(f.Path);
        return paths;
    }

    public static async Task<string?> FolderAsync(IntPtr hwnd, string startIn)
    {
        var p = new FolderPicker { SuggestedStartLocation = PickerLocationId.Downloads };
        p.FileTypeFilter.Add("*");
        Own(p, hwnd);
        var folder = await p.PickSingleFolderAsync();
        return folder?.Path;
    }
}

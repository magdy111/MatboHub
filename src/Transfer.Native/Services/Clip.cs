using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace Transfer.Services;

/// <summary>
/// The paths inside a drop, and nothing else. A drop that carries no files is ignored rather
/// than half-read, so the app never starts a job on something it could not name.
/// </summary>
public static class Clip
{
    public static bool HasFiles(DragEventArgs e) =>
        e.DataView.Contains(StandardDataFormats.StorageItems);

    public static async Task<IReadOnlyList<string>> PathsAsync(DragEventArgs e)
    {
        var paths = new List<string>();
        if (!HasFiles(e)) return paths;
        var items = await e.DataView.GetStorageItemsAsync();
        foreach (var item in items)
        {
            if (item is IStorageItem s && !string.IsNullOrWhiteSpace(s.Path)) paths.Add(s.Path);
        }
        return paths;
    }
}

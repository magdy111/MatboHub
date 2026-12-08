using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace MatboHub.Services;

/// <summary>
/// Keeps the Start menu entries present and pointing at the version that is actually current.
///
/// A shortcut stores one absolute path, and every update lands in a new version folder, so
/// without this the entry keeps opening the build from before the update, or a folder that the
/// next update deletes. Every entry is written into the per-user Start menu
/// (%APPDATA%\Microsoft\Windows\Start Menu\Programs), which needs no elevation: the Hub runs
/// unelevated and the install itself happens in an elevated helper, so writing the entry here
/// is the only way to put it in the folder of the account that is actually looking at it.
/// </summary>
public static class ShortcutService
{
    public static string ProgramsFolder =>
        Environment.GetFolderPath(Environment.SpecialFolder.Programs);

    /// <summary>The Hub's own entry.</summary>
    public static string ShortcutPath => Path.Combine(ProgramsFolder, "MatboHub.lnk");

    /// <summary>An app's entry, named after what the catalog calls it.</summary>
    public static string AppShortcutPath(string displayName) =>
        Path.Combine(ProgramsFolder, SafeFileName(displayName) + ".lnk");

    /// <summary>
    /// Called on every start. If the entry is gone, or points at a version that is no
    /// longer the one running, it is written again. Nothing here is allowed to stop the
    /// app from starting: a refused write is logged and forgotten.
    /// </summary>
    public static void Ensure()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe)) return;
            if (!exe.EndsWith("MatboHub.exe", StringComparison.OrdinalIgnoreCase)) return;

            // Only a copy living in the install folder owns the Start menu entry. A build
            // run from somewhere else must not repoint it.
            var folder = Path.GetDirectoryName(exe) ?? "";
            if (!InstallService.IsUnderFolder(folder, InstallService.AppRoot("matbo-hub")))
            {
                Log.Info("Shortcut: this copy is not in the install folder, leaving the entry alone");
                return;
            }

            var path = ShortcutPath;
            if (File.Exists(path))
            {
                var target = TargetOf(path);
                if (string.Equals(target.Trim(), exe.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                Log.Info($"Shortcut: it pointed at '{target}' while the app runs from '{exe}', repairing it");
            }
            else
            {
                Log.Info("Shortcut: it was missing, creating it");
            }

            PointAt(exe);
        }
        catch (Exception ex)
        {
            Log.Warn($"Shortcut: the check did not finish, starting anyway: {ex.Message}");
        }
    }

    /// <summary>
    /// An app's Start menu entry, written after every successful install. An update lands in a
    /// new version folder, so an entry that already exists is rewritten to the new exe; the old
    /// folder is deleted a moment later and an entry left pointing at it would be a dead click.
    /// </summary>
    public static void EnsureApp(string displayName, string? exePath)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(displayName))
            {
                Log.Warn("Shortcut: an app was installed without a name, so it gets no entry");
                return;
            }

            if (string.IsNullOrEmpty(exePath) || !File.Exists(exePath))
            {
                Log.Warn($"Shortcut: '{displayName}' not written, the exe is not there: {exePath}");
                return;
            }

            var path = AppShortcutPath(displayName);
            if (File.Exists(path))
            {
                var target = TargetOf(path);
                if (string.Equals(target.Trim(), exePath.Trim(), StringComparison.OrdinalIgnoreCase)) return;

                Log.Info($"Shortcut: '{displayName}' pointed at '{target}', moving it to {exePath}");
            }
            else
            {
                Log.Info($"Shortcut: '{displayName}' was missing, creating it");
            }

            Write(path, exePath, displayName);
        }
        catch (Exception ex)
        {
            Log.Warn($"Shortcut: '{displayName}' could not be written: {ex.Message}");
        }
    }

    /// <summary>
    /// Takes the app's entry away. Called when an app is removed, so the Start menu does not keep
    /// a shortcut to a folder that no longer exists.
    /// </summary>
    public static void RemoveApp(string displayName)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(displayName)) return;

            var path = AppShortcutPath(displayName);
            if (!File.Exists(path)) return;

            File.Delete(path);
            Log.Info($"Shortcut: '{displayName}' removed");
        }
        catch (Exception ex)
        {
            Log.Warn($"Shortcut: '{displayName}' could not be removed: {ex.Message}");
        }
    }

    public static void PointAt(string? exePath)
    {
        try
        {
            if (string.IsNullOrEmpty(exePath) || !File.Exists(exePath))
            {
                Log.Warn($"Shortcut: not written, the exe is not there: {exePath}");
                return;
            }

            // The build called Apps Hub put a shortcut with that name here. Drop it so there are not two.
            try { File.Delete(Path.Combine(ProgramsFolder, "Apps Hub.lnk")); } catch (Exception) { }

            Write(ShortcutPath, exePath, "MatboHub");
        }
        catch (Exception ex)
        {
            Log.Warn($"Shortcut: could not be written: {ex.Message}");
        }
    }

    // The entry is written and read through the shell's own COM objects, typed, rather than
    // through a late-bound WScript.Shell call. The late-bound call runs on the launch thread and
    // when it fails the failure arrives as a stowed exception that nothing above it can catch:
    // that is what killed the Hub every time it started from its install folder. A typed
    // interface fails as an ordinary exception the caller can log.
    [ComImport]
    [Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLinkCoClass
    {
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cch, IntPtr pfd, uint fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cch);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cch);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cch);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        void GetHotkey(out short pwHotkey);
        void SetHotkey(short wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cch, out int piIcon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
        void Resolve(IntPtr hwnd, uint fFlags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("0000010b-0000-0000-C000-000000000046")]
    private interface IPersistFile
    {
        void GetClassID(out Guid pClassID);
        [PreserveSig]
        int IsDirty();
        void Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, uint dwMode);
        void Save([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, [MarshalAs(UnmanagedType.Bool)] bool fRemember);
        void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string pszFileName);
        void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string ppszFileName);
    }

    private const uint StgmRead = 0;

    private static IShellLinkW NewLink() => (IShellLinkW)new ShellLinkCoClass();

    private static void Release(object com)
    {
        try
        {
            if (Marshal.IsComObject(com)) Marshal.ReleaseComObject(com);
        }
        catch (Exception)
        {
        }
    }

    private static void Write(string path, string exePath, string description)
    {
        var folder = Path.GetDirectoryName(exePath) ?? "";
        var link = NewLink();
        try
        {
            link.SetPath(exePath);
            link.SetWorkingDirectory(folder);
            link.SetIconLocation(exePath, 0);
            link.SetDescription(description);
            ((IPersistFile)link).Save(path, true);
            Log.Info($"Shortcut: '{Path.GetFileName(path)}' now points at {exePath}");
        }
        finally
        {
            Release(link);
        }
    }

    private static string TargetOf(string path)
    {
        try
        {
            var link = NewLink();
            try
            {
                ((IPersistFile)link).Load(path, StgmRead);
                var buffer = new StringBuilder(1024);
                link.GetPath(buffer, buffer.Capacity, IntPtr.Zero, 0);
                return buffer.ToString();
            }
            finally
            {
                Release(link);
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Shortcut: the current target could not be read: {ex.Message}");
            return "";
        }
    }

    private static string SafeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var text = name.Trim();
        foreach (var c in invalid)
        {
            text = text.Replace(c, '-');
        }

        return text.Length == 0 ? "App" : text;
    }
}

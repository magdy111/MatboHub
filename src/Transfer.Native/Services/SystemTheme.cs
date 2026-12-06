using System;
using Microsoft.Win32;

namespace Transfer.Services;

/// <summary>Which way Windows is set, so the tray icon and the window agree with the taskbar.</summary>
public static class SystemTheme
{
    public static bool IsLight
    {
        get
        {
            try
            {
                using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                return k?.GetValue("AppsUseLightTheme") is int v && v == 1;
            }
            catch { return false; }
        }
    }
}

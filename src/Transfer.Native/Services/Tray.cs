using System;
using System.Runtime.InteropServices;
using Transfer.Design;

namespace Transfer.Services;

/// <summary>
/// The notification-area icon, built on Shell_NotifyIcon and owning a message-only window of
/// its own, so it never touches the main window's message loop. One icon per app: building
/// again replaces what is there instead of adding a second copy.
/// </summary>
public sealed class Tray : IDisposable
{
    const int WM_APP = 0x8000, WM_TRAY = WM_APP + 1;
    const int WM_RBUTTONUP = 0x0205, WM_LBUTTONUP = 0x0202, WM_COMMAND = 0x0111;
    const int NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2;
    const int NIF_MESSAGE = 1, NIF_ICON = 2, NIF_TIP = 4;
    const int MF_STRING = 0, MF_SEPARATOR = 0x800, TPM_RETURNCMD = 0x100, TPM_RIGHTBUTTON = 2;
    const int IMAGE_ICON = 1, LR_LOADFROMFILE = 0x10;
    const int HWND_MESSAGE = -3;
    const int ID_OPEN = 1001, ID_LANG = 1002, ID_EXIT = 1003;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WNDCLASSEX
    {
        public int cbSize, style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra, cbWndExtra;
        public IntPtr hInstance, hIcon, hCursor, hbrBackground;
        public string? lpszMenuName, lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct NOTIFYICONDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public int uID, uFlags, uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public int dwState, dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public int uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public int dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public POINT pt; }

    delegate IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern ushort RegisterClassEx(ref WNDCLASSEX c);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateWindowEx(int ex, string cls, string name, int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
    [DllImport("user32.dll")] static extern IntPtr DefWindowProc(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr h);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern bool Shell_NotifyIcon(int msg, ref NOTIFYICONDATA d);
    [DllImport("user32.dll")] static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool AppendMenu(IntPtr m, int flags, IntPtr id, string text);
    [DllImport("user32.dll")] static extern int TrackPopupMenu(IntPtr m, int flags, int x, int y, int res, IntPtr h, IntPtr r);
    [DllImport("user32.dll")] static extern bool DestroyMenu(IntPtr m);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr LoadImage(IntPtr inst, string name, int type, int cx, int cy, int load);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr i);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string? name);

    readonly WndProc _proc;           // held so the delegate is never collected
    readonly string _className = "TransferTray_" + Guid.NewGuid().ToString("N");
    IntPtr _hwnd;
    IntPtr _icon;
    NOTIFYICONDATA _data;
    string _tooltip = "Transfer";
    bool _added;

    public event Action? Open;
    public event Action? ToggleLanguage;
    public event Action? Exit;

    public Tray()
    {
        _proc = Handle;
        var wc = new WNDCLASSEX
        {
            cbSize = Marshal.SizeOf<WNDCLASSEX>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_proc),
            hInstance = GetModuleHandle(null),
            lpszClassName = _className
        };
        RegisterClassEx(ref wc);
        _hwnd = CreateWindowEx(0, _className, "Transfer", 0, 0, 0, 0, 0, new IntPtr(HWND_MESSAGE), IntPtr.Zero, wc.hInstance, IntPtr.Zero);
    }

    /// <summary>Builds the icon again from scratch: the language changes its tooltip and its menu.</summary>
    public void Build(string tooltip)
    {
        _tooltip = tooltip;
        if (_icon != IntPtr.Zero) { DestroyIcon(_icon); _icon = IntPtr.Zero; }
        var file = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", SystemTheme.IsLight ? "tray-dark.png" : "tray-light.png");
        _icon = LoadImage(IntPtr.Zero, file, IMAGE_ICON, 16, 16, LR_LOADFROMFILE);

        _data = new NOTIFYICONDATA
        {
            cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
            hWnd = _hwnd,
            uID = 1,
            uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP,
            uCallbackMessage = WM_TRAY,
            hIcon = _icon,
            szTip = _tooltip.Length > 100 ? _tooltip[..100] : _tooltip,
            szInfo = "",
            szInfoTitle = ""
        };
        Shell_NotifyIcon(_added ? NIM_MODIFY : NIM_ADD, ref _data);
        _added = true;
    }

    IntPtr Handle(IntPtr h, uint msg, IntPtr w, IntPtr l)
    {
        if (msg == WM_TRAY)
        {
            var e = (int)l;
            if (e == WM_LBUTTONUP) { Open?.Invoke(); return IntPtr.Zero; }
            if (e == WM_RBUTTONUP) { ShowMenu(); return IntPtr.Zero; }
        }
        return DefWindowProc(h, msg, w, l);
    }

    void ShowMenu()
    {
        GetCursorPos(out var p);
        var menu = CreatePopupMenu();
        AppendMenu(menu, MF_STRING, new IntPtr(ID_OPEN), Localization.IsArabic ? "فتح نقل" : "Open Transfer");
        AppendMenu(menu, MF_STRING, new IntPtr(ID_LANG), Localization.IsArabic ? "English" : "العربية");
        AppendMenu(menu, MF_SEPARATOR, IntPtr.Zero, "");
        AppendMenu(menu, MF_STRING, new IntPtr(ID_EXIT), Localization.IsArabic ? "خروج" : "Quit");
        SetForegroundWindow(_hwnd);
        var id = TrackPopupMenu(menu, TPM_RETURNCMD | TPM_RIGHTBUTTON, p.X, p.Y, 0, _hwnd, IntPtr.Zero);
        DestroyMenu(menu);
        PostMessage(_hwnd, 0x0000, IntPtr.Zero, IntPtr.Zero);
        if (id == ID_OPEN) Open?.Invoke();
        else if (id == ID_LANG) ToggleLanguage?.Invoke();
        else if (id == ID_EXIT) Exit?.Invoke();
    }

    public void Dispose()
    {
        if (_added) { Shell_NotifyIcon(NIM_DELETE, ref _data); _added = false; }
        if (_icon != IntPtr.Zero) { DestroyIcon(_icon); _icon = IntPtr.Zero; }
        if (_hwnd != IntPtr.Zero) { DestroyWindow(_hwnd); _hwnd = IntPtr.Zero; }
    }
}

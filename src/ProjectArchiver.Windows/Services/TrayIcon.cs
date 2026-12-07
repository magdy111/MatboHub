using System.Runtime.InteropServices;
using ProjectArchiver.Core;

namespace ProjectArchiver.Services;

/// <summary>
/// The icon in the notification area, which is the difference between a copy that owns the window
/// for twenty minutes and one that gets out of the way.
///
/// WinUI has no tray API, so this is the Win32 one: a message-only window on its own thread, an
/// icon added to the notification area, and a menu on right-click. Every step is guarded: if a
/// machine refuses any of it the app logs the reason, <see cref="Active"/> stays false, and the
/// window keeps its ordinary behaviour of ending the app when it is closed. A tray icon that
/// half-works and hides the window with no way back would be worse than no tray icon.
/// </summary>
public sealed class TrayIcon : IDisposable
{
    private const int WM_APP = 0x8000;
    private const int WM_TRAY = WM_APP + 1;
    private const int WM_LBUTTONUP = 0x0202;
    private const int WM_RBUTTONUP = 0x0205;
    private const int IDM_OPEN = 1;
    private const int IDM_EXIT = 2;

    private static TrayIcon? _current;
    private static readonly NativeMethods.WndProc Proc = WindowProc;

    private IntPtr _window;
    private IntPtr _icon;
    private Thread? _thread;

    public bool Active { get; private set; }

    public static TrayIcon? Current => _current;

    public static TrayIcon? Start()
    {
        try
        {
            var tray = new TrayIcon();
            _current = tray;
            tray._thread = new Thread(tray.Run) { IsBackground = true, Name = "tray" };
            tray._thread.SetApartmentState(ApartmentState.STA);
            tray._thread.Start();
            return tray;
        }
        catch (Exception ex)
        {
            AppLog.Warn("tray: could not start (" + ex.Message + ")");
            return null;
        }
    }

    private void Run()
    {
        try
        {
            var instance = NativeMethods.GetModuleHandleW(null);
            var wc = new NativeMethods.WNDCLASSEXW
            {
                cbSize = (uint)Marshal.SizeOf<NativeMethods.WNDCLASSEXW>(),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(Proc),
                hInstance = instance,
                lpszClassName = "ProjectArchiverTray",
            };

            if (NativeMethods.RegisterClassExW(ref wc) == 0)
            {
                AppLog.Warn("tray: the window class was refused");
                return;
            }

            // HWND_MESSAGE (-3): a window that exists only to receive messages, which is all the
            // notification area needs.
            _window = NativeMethods.CreateWindowExW(0, "ProjectArchiverTray", "Project Archiver", 0,
                0, 0, 0, 0, new IntPtr(-3), IntPtr.Zero, instance, IntPtr.Zero);
            if (_window == IntPtr.Zero)
            {
                AppLog.Warn("tray: the hidden window could not be created");
                return;
            }

            var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
            if (File.Exists(iconPath))
                _icon = NativeMethods.LoadImageW(IntPtr.Zero, iconPath, 1 /*IMAGE_ICON*/, 0, 0,
                    0x10 /*LR_LOADFROMFILE*/ | 0x40 /*LR_DEFAULTSIZE*/);

            var data = new NativeMethods.NOTIFYICONDATAW
            {
                cbSize = (uint)Marshal.SizeOf<NativeMethods.NOTIFYICONDATAW>(),
                hWnd = _window,
                uID = 1,
                uFlags = 0x1 /*NIF_MESSAGE*/ | 0x2 /*NIF_ICON*/ | 0x4 /*NIF_TIP*/,
                uCallbackMessage = WM_TRAY,
                hIcon = _icon,
                szTip = "Project Archiver",
            };

            if (!NativeMethods.Shell_NotifyIconW(0 /*NIM_ADD*/, ref data))
            {
                AppLog.Warn("tray: the icon was refused");
                return;
            }

            Active = true;
            AppLog.Info("tray: icon added");

            while (NativeMethods.GetMessageW(out var message, IntPtr.Zero, 0, 0) > 0)
            {
                NativeMethods.TranslateMessage(ref message);
                NativeMethods.DispatchMessageW(ref message);
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("tray: " + ex.Message);
        }
    }

    private static IntPtr WindowProc(IntPtr window, uint message, IntPtr wParam, IntPtr lParam)
    {
        if (message == WM_TRAY)
        {
            int what = (int)(lParam.ToInt64() & 0xFFFF);
            if (what == WM_LBUTTONUP) _current?.ShowWindow();
            else if (what == WM_RBUTTONUP) _current?.Menu();
            return IntPtr.Zero;
        }
        return NativeMethods.DefWindowProcW(window, message, wParam, lParam);
    }

    private void ShowWindow()
    {
        var shell = App.Shell;
        if (shell == null) return;

        shell.DispatcherQueue.TryEnqueue(() =>
        {
            try
            {
                shell.AppWindow.Show();
                NativeMethods.SetForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(shell));
            }
            catch (Exception ex)
            {
                AppLog.Warn("tray: showing the window failed (" + ex.Message + ")");
            }
        });
    }

    private void Menu()
    {
        var menu = NativeMethods.CreatePopupMenu();
        if (menu == IntPtr.Zero) return;

        try
        {
            NativeMethods.AppendMenuW(menu, 0, IDM_OPEN, Words.Rtl ? "افتح النافذة" : "Open the window");
            NativeMethods.AppendMenuW(menu, 0x800 /*MF_SEPARATOR*/, 0, null);
            NativeMethods.AppendMenuW(menu, 0, IDM_EXIT, Words.Rtl ? "إغلاق" : "Exit");

            // Without this the menu does not close when he clicks somewhere else.
            NativeMethods.SetForegroundWindow(_window);
            NativeMethods.GetCursorPos(out var point);

            int chosen = NativeMethods.TrackPopupMenu(menu,
                0x0100 /*TPM_RETURNCMD*/ | 0x0002 /*TPM_RIGHTBUTTON*/,
                point.X, point.Y, 0, _window, IntPtr.Zero);

            if (chosen == IDM_OPEN) ShowWindow();
            else if (chosen == IDM_EXIT)
            {
                var shell = App.Shell;
                if (shell == null) App.Quit();
                else shell.DispatcherQueue.TryEnqueue(App.Quit);
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("tray: the menu failed (" + ex.Message + ")");
        }
        finally
        {
            NativeMethods.DestroyMenu(menu);
        }
    }

    public void Dispose()
    {
        try
        {
            if (_window != IntPtr.Zero)
            {
                var data = new NativeMethods.NOTIFYICONDATAW
                {
                    cbSize = (uint)Marshal.SizeOf<NativeMethods.NOTIFYICONDATAW>(),
                    hWnd = _window,
                    uID = 1,
                };
                NativeMethods.Shell_NotifyIconW(2 /*NIM_DELETE*/, ref data);
                NativeMethods.DestroyWindow(_window);
            }
            if (_icon != IntPtr.Zero) NativeMethods.DestroyIcon(_icon);
        }
        catch { /* shutting down */ }

        Active = false;
        if (ReferenceEquals(_current, this)) _current = null;
    }
}

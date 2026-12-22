using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Windows.Graphics;

namespace MatboHub.Services;

/// <summary>
/// Where the window opens and what it comes back as. He moves it between screens and changes the
/// scaling all day, so the rules are his: the Hub opens on the screen the pointer is on, and it
/// comes back the same size it was left even when the screen under it or the scaling has changed.
/// The size is kept in physical pixels with the scaling it was taken at, so it can be scaled back
/// to the same apparent size on a screen that draws differently.
/// </summary>
public static class WindowPlacement
{
    private static IntPtr _window;

    /// <summary>The window this is about, kept here so the scaling can be read from it.</summary>
    public static void NoteWindow(IntPtr window) => _window = window;

    /// <summary>
    /// Places and sizes the window. Called before it is shown, so nothing jumps afterwards.
    /// </summary>
    public static void Place(AppWindow window, HubSettings settings)
    {
        try
        {
            var areas = DisplayArea.FindAll();
            if (areas is null || areas.Count == 0) return;

            var target = UnderPointer(areas) ?? areas[0];

            var width = Math.Clamp(settings.WindowWidth, 900, 6000);
            var height = Math.Clamp(settings.WindowHeight, 600, 4000);
            var dpi = settings.WindowDpi <= 0 ? 96 : settings.WindowDpi;
            var currentDpi = Dpi();

            var sameScreen = settings.WindowScreen.Length > 0 &&
                             string.Equals(settings.WindowScreen, Key(target.WorkArea), StringComparison.Ordinal);

            if (sameScreen && settings.WindowX != 0 && settings.WindowY != 0)
            {
                // The same screen it was left on: the same corner, the same size, kept inside the
                // work area so a taskbar that moved cannot hide the title.
                var x = Math.Clamp(settings.WindowX, target.WorkArea.X, target.WorkArea.X + target.WorkArea.Width - 200);
                var y = Math.Clamp(settings.WindowY, target.WorkArea.Y, target.WorkArea.Y + target.WorkArea.Height - 120);
                Fit(window, target, x, y, width, height);
                Log.Info($"Window: back at {x},{y} {width}x{height} on the same screen");
                return;
            }

            // A different screen, or one that was unplugged, or a different scaling: the same
            // apparent size on the screen the pointer is on, centred rather than half off an edge.
            if (settings.WindowScreen.Length > 0 && currentDpi != dpi)
            {
                var scale = (double)currentDpi / dpi;
                width = (int)Math.Round(width * scale);
                height = (int)Math.Round(height * scale);
                Log.Info($"Window: the scaling changed from {dpi} to {currentDpi}, the size is {width}x{height} to look the same");
            }

            var area = target.WorkArea;
            var left = area.X + Math.Max(0, (area.Width - width) / 2);
            var top = area.Y + Math.Max(0, (area.Height - height) / 2);
            Fit(window, target, left, top, width, height);
            Log.Info($"Window: opened on the screen with the pointer at {left},{top} {width}x{height}");
        }
        catch (Exception ex)
        {
            Log.Warn($"Window: the placement could not be worked out ({ex.Message})");
        }
    }

    /// <summary>Keeps what the window is now, so the next start comes back to it.</summary>
    public static void Remember(AppWindow window, HubSettings settings)
    {
        try
        {
            var size = window.Size;
            var position = window.Position;

            if (window.Presenter is OverlappedPresenter presenter)
            {
                settings.WindowMaximized = presenter.State == OverlappedPresenterState.Maximized;
                if (presenter.State != OverlappedPresenterState.Restored)
                {
                    // A maximized window has no position of its own worth keeping: the restored
                    // size is already in settings from the last time it was a real window.
                    SettingsStore.Save(settings);
                    return;
                }
            }

            if (size.Width >= 400 && size.Height >= 300)
            {
                settings.WindowWidth = size.Width;
                settings.WindowHeight = size.Height;
                settings.WindowX = position.X;
                settings.WindowY = position.Y;
                settings.WindowDpi = Dpi();
                if (DisplayArea.GetFromWindowId(window.Id, DisplayAreaFallback.Nearest) is { } area)
                {
                    settings.WindowScreen = Key(area.WorkArea);
                }
            }

            SettingsStore.Save(settings);
        }
        catch (Exception ex)
        {
            Log.Warn($"Window: the placement could not be remembered ({ex.Message})");
        }
    }

    private static void Fit(AppWindow window, DisplayArea area, int x, int y, int width, int height)
    {
        var work = area.WorkArea;
        width = Math.Clamp(width, 900, Math.Max(900, work.Width - 40));
        height = Math.Clamp(height, 600, Math.Max(600, work.Height - 40));

        window.Move(new PointInt32(x, y));
        window.Resize(new SizeInt32(width, height));
    }

    private static DisplayArea? UnderPointer(IReadOnlyList<DisplayArea> areas)
    {
        if (!GetCursorPos(out var point)) return null;

        foreach (var area in areas)
        {
            var work = area.WorkArea;
            if (point.X >= work.X && point.X < work.X + work.Width &&
                point.Y >= work.Y && point.Y < work.Y + work.Height)
            {
                return area;
            }
        }

        return null;
    }

    /// <summary>The work area as a stable name, so "the same screen" survives a restart.</summary>
    private static string Key(RectInt32 work) => $"{work.X},{work.Y},{work.Width},{work.Height}";

    private static int Dpi()
    {
        try
        {
            if (_window == IntPtr.Zero) return 96;
            var dpi = GetDpiForWindow(_window);
            return dpi == 0 ? 96 : (int)dpi;
        }
        catch (Exception)
        {
            return 96;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out POINT point);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr window);
}

using System;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;

namespace MatboHub.Services;

/// <summary>What the taskbar button is saying: nothing, a real amount, or "something is happening".</summary>
public enum TaskbarState
{
    None = 0,
    Indeterminate = 1,
    Normal = 2,
    Error = 4,
    Paused = 8
}

/// <summary>
/// The download in the taskbar, the way every installer does it: the button under the window
/// shows how far the transfer has got, so the Hub can be behind another window and still answer
/// the one question a person asks of it. The interface is Windows' own (ITaskbarList3) and is
/// created once; every failure is a log line and nothing else, because a missing progress bar is
/// never a reason for a download to stop.
/// </summary>
public static class TaskbarProgress
{
    private static ITaskbarList3? _list;
    private static IntPtr _window;
    private static TaskbarState _state = TaskbarState.None;
    private static double _fraction;
    private static bool _failed;

    /// <summary>Points the progress at this window. Safe to call more than once.</summary>
    public static void Attach(IntPtr window)
    {
        if (window == IntPtr.Zero) return;
        _window = window;

        try
        {
            if (_list is null)
            {
                _list = (ITaskbarList3)new TaskbarListClass();
                _list.HrInit();
                Log.Info("Taskbar: progress is available on the window button");
            }

            if (_state != TaskbarState.None) Apply(_state, _fraction);
        }
        catch (Exception ex)
        {
            if (!_failed) Log.Warn($"Taskbar: progress is not available ({ex.Message})");
            _failed = true;
            _list = null;
        }
    }

    /// <summary>Shows a fraction of a transfer. 0 to 1; anything else clears the bar.</summary>
    public static void Set(double fraction, TaskbarState state)
    {
        if (double.IsNaN(fraction)) fraction = 0;
        _fraction = Math.Clamp(fraction, 0, 1);
        _state = state;
        Apply(state, _fraction);
    }

    /// <summary>Something is happening but there is no honest fraction yet.</summary>
    public static void Indeterminate()
    {
        _state = TaskbarState.Indeterminate;
        Apply(_state, 0);
    }

    public static void Clear()
    {
        _state = TaskbarState.None;
        _fraction = 0;
        Apply(TaskbarState.None, 0);
    }

    private static void Apply(TaskbarState state, double fraction)
    {
        if (_list is null || _window == IntPtr.Zero || _failed) return;

        void Run()
        {
            try
            {
                var list = _list;
                if (list is null) return;

                if (state == TaskbarState.None)
                {
                    list.SetProgressState(_window, TaskbarState.None);
                    return;
                }

                list.SetProgressState(_window, state);
                if (state != TaskbarState.Indeterminate)
                {
                    const ulong total = 1000;
                    list.SetProgressValue(_window, (ulong)Math.Round(fraction * total), total);
                }
            }
            catch (Exception ex)
            {
                if (!_failed) Log.Warn($"Taskbar: the progress could not be set ({ex.Message})");
                _failed = true;
            }
        }

        // The button belongs to the window's thread, so the call goes there when it can.
        var queue = App.Main?.DispatcherQueue;
        if (queue is null || queue.HasThreadAccess) Run();
        else queue.TryEnqueue(DispatcherQueuePriority.Low, Run);
    }

    // -- Windows' own interface, declared only as far as it is used ---------------------------

    [ComImport]
    [Guid("56FDF344-FD6D-11d0-958A-006097C9A090")]
    private class TaskbarListClass
    {
    }

    [ComImport]
    [Guid("ea1afb91-9e28-4b86-90e9-9e9f8a5eefaf")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITaskbarList3
    {
        void HrInit();
        void AddTab(IntPtr hwnd);
        void DeleteTab(IntPtr hwnd);
        void ActivateTab(IntPtr hwnd);
        void SetActiveAlt(IntPtr hwnd);
        void MarkFullscreenWindow(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool fullscreen);
        void SetProgressValue(IntPtr hwnd, ulong completed, ulong total);
        void SetProgressState(IntPtr hwnd, TaskbarState state);
    }
}

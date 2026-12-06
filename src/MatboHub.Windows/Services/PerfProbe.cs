using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml.Media;

namespace MatboHub.Services;

/// <summary>
/// Frame times, measured between two composition frames on the machine the Hub is running on.
///
/// A frame that misses 16.7ms is what a person calls a stutter, so the summary counts the frames
/// that went over budget instead of averaging them away: a median of 16ms with forty frames at
/// 90ms still stutters, and an average would hide exactly that.
///
/// Nothing here is estimated and nothing is sent anywhere. The numbers are written to the data
/// folder and to the log, and the settings summary carries them, so they can be copied and sent
/// back without opening a console.
/// </summary>
public static class PerfProbe
{
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern int GetDeviceCaps(IntPtr dc, int index);

    /// <summary>VREFRESH: the display's refresh rate in Hz, as the display driver reports it.</summary>
    private const int VRefresh = 116;

    /// <summary>
    /// Reads the panel's rate from the window's own display. Nothing is assumed: a 120Hz panel
    /// gets 8.3ms, a 60Hz panel 16.7ms. A headless or virtual display that will not answer
    /// leaves the 60Hz default in place rather than reporting a budget it made up.
    /// </summary>
    public static void ReadRefreshRate(IntPtr hwnd)
    {
        try
        {
            var dc = GetDC(hwnd);
            if (dc == IntPtr.Zero) return;

            var hz = GetDeviceCaps(dc, VRefresh);
            ReleaseDC(hwnd, dc);

            if (hz > 1) RefreshRate = hz;
            Log.Info($"Perf: the display reports {RefreshRate:0}Hz, so a frame has {1000.0 / RefreshRate:0.0}ms");
        }
        catch (Exception ex)
        {
            Log.Warn($"Perf: the refresh rate could not be read, keeping {RefreshRate:0}Hz ({ex.Message})");
        }
    }

    /// <summary>
    /// The panel's own rate, set once the window exists. The budget a frame has is whatever that
    /// rate allows - 16.7ms at 60Hz, 8.3ms at 120Hz - because measuring a 120Hz panel against
    /// 16.7ms would call a dropped frame smooth.
    /// </summary>
    public static double RefreshRate { get; set; } = 60;

    private static double Budget => 1000.0 / (RefreshRate > 1 ? RefreshRate : 60);

    /// <summary>Two frames dropped in a row: the point where a scroll reads as a hitch.</summary>
    private static double Half => Budget * 2;

    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static readonly List<double> Frames = new();
    private static readonly Dictionary<string, string> Measured = new();
    private static long _previous;
    private static bool _hooked;
    private static string _label = "";

    /// <summary>
    /// Starts measuring, and does nothing when the same measurement is already running: a scroll
    /// raises a change event for every step of the gesture, and clearing the samples on each one
    /// would leave only the last step to be measured.
    /// </summary>
    public static void Begin(string label)
    {
        try
        {
            if (Log.DataDirectoryOverride is not null) return;
            if (_hooked && _label == label) return;

            if (_hooked)
            {
                CompositionTarget.Rendering -= OnFrame;
                _hooked = false;
            }

            Frames.Clear();
            _label = label;
            _previous = 0;
            CompositionTarget.Rendering += OnFrame;
            _hooked = true;
        }
        catch (Exception ex)
        {
            Log.Warn($"Perf: the {label} measurement could not start ({ex.Message})");
        }
    }

    /// <summary>Stops measuring and records one line. Fewer than ten frames is not a measurement.</summary>
    public static void End()
    {
        try
        {
            if (_hooked)
            {
                CompositionTarget.Rendering -= OnFrame;
                _hooked = false;
            }

            if (Frames.Count < 10 || _label.Length == 0) return;

            var sorted = Frames.OrderBy(f => f).ToList();
            var median = sorted[sorted.Count / 2];
            var p95 = sorted[Math.Min(sorted.Count - 1, (int)Math.Round(sorted.Count * 0.95))];
            var worst = sorted[sorted.Count - 1];
            var over = Frames.Count(f => f > Budget);
            var overHalf = Frames.Count(f => f > Half);

            // The count over budget comes first because that is the pass condition: zero frames
            // over the budget is a locked panel, and everything after it only says by how much.
            var line = string.Format(
                "{0}: {1} over {2:0.0}ms ({3:0}Hz) - {4}; median {5:0.0}ms, p95 {6:0.0}ms, worst {7:0.0}ms, {8} over {9:0.0}ms, {10} frames",
                _label, over, Budget, RefreshRate, over == 0 ? "locked" : "stutter",
                median, p95, worst, overHalf, Half, Frames.Count);

            Measured[_label] = line;
            Log.Info("Perf " + line);
            WriteFile();
        }
        catch (Exception ex)
        {
            Log.Warn($"Perf: the measurement could not be read out ({ex.Message})");
        }
    }

    /// <summary>What has been measured so far, one line each, for the settings summary.</summary>
    public static string Summary()
    {
        lock (Measured)
        {
            return Measured.Count == 0
                ? ""
                : string.Join(Environment.NewLine, Measured.OrderBy(p => p.Key).Select(p => p.Value));
        }
    }

    /// <summary>
    /// The same lines in the data folder, so they survive the log being cleared and can be picked
    /// up with the button that already opens that folder.
    /// </summary>
    private static void WriteFile()
    {
        try
        {
            var path = Path.Combine(Log.DataDirectory, "perf.txt");
            Directory.CreateDirectory(Log.DataDirectory);
            File.WriteAllLines(path, Measured.OrderBy(p => p.Key).Select(p => p.Value));
        }
        catch (Exception ex)
        {
            Log.Warn($"Perf: perf.txt could not be written ({ex.Message})");
        }
    }

    private static void OnFrame(object? sender, object e)
    {
        try
        {
            var now = Clock.ElapsedTicks;
            if (_previous != 0)
            {
                var ms = (now - _previous) * 1000.0 / Stopwatch.Frequency;

                // A gap of more than half a second is not a slow frame, it is the window sitting
                // still with nothing to draw. Counting it would report a stutter that never
                // happened.
                if (ms < 500) Frames.Add(ms);
            }

            _previous = now;
        }
        catch
        {
            // Measuring must never be the reason a frame is lost.
        }
    }
}

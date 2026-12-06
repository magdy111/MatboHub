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
/// A frame that misses its budget is what a person calls a stutter, so the summary counts the
/// frames that went over instead of averaging them away: a median of 16ms with forty frames at
/// 90ms still stutters, and an average would hide exactly that.
///
/// The budget is not assumed to be 60Hz. The display is asked for every mode it supports at the
/// resolution it is already in, the highest rate among them is requested, and the budget comes
/// from the rate actually in effect afterwards - read back, not from what was asked for. When
/// the two differ that difference is the finding, so both are printed.
///
/// Nothing here is estimated and nothing is sent anywhere. The numbers go to the log, to
/// perf.txt in the data folder, and into the summary the settings page already copies, so they
/// can be sent back without opening a console.
/// </summary>
public static class PerfProbe
{
    // ---- the display ---------------------------------------------------

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DevMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        public ushort SpecVersion, DriverVersion, Size, DriverExtra;
        public uint Fields;
        public int PositionX, PositionY;
        public uint DisplayOrientation, DisplayFixedOutput;
        public short Color, Duplex, YResolution, TTOption, Collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string FormName;
        public ushort LogPixels;
        public uint BitsPerPel, PelsWidth, PelsHeight, DisplayFlags, DisplayFrequency;
        public uint IcMMethod, IcMIntent, MediaType, DitherType, Reserved1, Reserved2, PanningWidth, PanningHeight;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettingsW(string? deviceName, int modeNum, ref DevMode devMode);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ChangeDisplaySettingsExW(string? deviceName, ref DevMode devMode, IntPtr hwnd, uint flags, IntPtr param);

    /// <summary>Ask for the mode list instead of one mode.</summary>
    private const int EnumerateCurrent = -1;

    /// <summary>Keep the choice, the way the display settings page does, so it is not undone on exit.</summary>
    private const uint CdsUpdateRegistry = 0x01;

    private const int DispChangeSuccessful = 0;

    /// <summary>Fields this app is allowed to speak about. The resolution is never one of them.</summary>
    private const uint DmBitsPerPel = 0x00040000;
    private const uint DmPelsWidth = 0x00080000;
    private const uint DmPelsHeight = 0x00100000;
    private const uint DmDisplayFrequency = 0x00400000;

    /// <summary>Anything above this is a driver reporting nonsense, not a panel.</summary>
    private const uint HighestBelievable = 500;

    /// <summary>The highest rate the panel offers at the resolution it is already in.</summary>
    public static uint RequestedRate { get; private set; }

    /// <summary>The rate the display is actually in now, read back from Windows.</summary>
    public static uint CurrentRate { get; private set; } = 60;

    /// <summary>The budget a frame has, from the rate in effect rather than the one asked for.</summary>
    private static double Budget => 1000.0 / (CurrentRate > 1 ? CurrentRate : 60);

    /// <summary>Two frames dropped in a row: the point where a scroll reads as a hitch.</summary>
    private static double Half => Budget * 2;

    /// <summary>
    /// Asks the panel for its highest rate, then reads back what it actually took.
    ///
    /// Only the rate is touched: the resolution, the bit depth and the position stay exactly as
    /// they are, and a mode is only considered when it matches the resolution already in use. If
    /// the request is refused the readback says so and the budget follows the readback, because
    /// the frames are drawn at the rate that is real, not the one that was asked for.
    /// </summary>
    public static void ReadRefreshRate(IntPtr hwnd)
    {
        // A capture or a headless run has no display of the user's to change.
        if (Log.DataDirectoryOverride is not null) return;

        try
        {
            var current = Current();
            if (current is null) return;

            var inUse = current.Value;
            CurrentRate = inUse.DisplayFrequency > 1 ? inUse.DisplayFrequency : 60;

            var best = HighestMode(inUse);
            if (best > 1) RequestedRate = best;

            if (best <= 1 || inUse.DisplayFrequency >= best)
            {
                Log.Info($"Perf: display at {CurrentRate}Hz, the highest it offers at this resolution is {RequestedRate}Hz, nothing to ask for");
                return;
            }

            var wanted = inUse;
            wanted.Size = (ushort)Marshal.SizeOf<DevMode>();
            wanted.Fields = DmPelsWidth | DmPelsHeight | DmBitsPerPel | DmDisplayFrequency;
            wanted.DisplayFrequency = best;

            var result = ChangeDisplaySettingsExW(null, ref wanted, IntPtr.Zero, CdsUpdateRegistry, IntPtr.Zero);

            // Read the display back instead of trusting the return code: some drivers report
            // success and stay where they were.
            var after = Current();
            if (after is not null && after.Value.DisplayFrequency > 1) CurrentRate = after.Value.DisplayFrequency;

            Log.Info(result == DispChangeSuccessful
                ? $"Perf: asked for {best}Hz, the display now reports {CurrentRate}Hz"
                : $"Perf: asked for {best}Hz and Windows answered {result}, the display reports {CurrentRate}Hz");
        }
        catch (Exception ex)
        {
            Log.Warn($"Perf: the display rate could not be read or raised, measuring at {CurrentRate}Hz ({ex.Message})");
        }
    }

    private static DevMode? Current()
    {
        var mode = new DevMode { Size = (ushort)Marshal.SizeOf<DevMode>() };
        return EnumDisplaySettingsW(null, EnumerateCurrent, ref mode) ? mode : null;
    }

    /// <summary>The highest rate offered at this resolution and depth, from the panel's own mode list.</summary>
    private static uint HighestMode(DevMode inUse)
    {
        uint best = 0;
        for (var i = 0; ; i++)
        {
            var mode = new DevMode { Size = (ushort)Marshal.SizeOf<DevMode>() };
            if (!EnumDisplaySettingsW(null, i, ref mode)) break;

            if (mode.PelsWidth != inUse.PelsWidth || mode.PelsHeight != inUse.PelsHeight) continue;
            if (mode.BitsPerPel != inUse.BitsPerPel) continue;
            if (mode.DisplayFrequency > HighestBelievable) continue;

            if (mode.DisplayFrequency > best) best = mode.DisplayFrequency;
        }

        return best;
    }

    // ---- the measurement -----------------------------------------------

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
    ///
    /// The display is re-read here as well as at startup, because a panel can be moved to another
    /// port or another machine can take over the session, and the budget must follow it.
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

            ReadRefreshRate(IntPtr.Zero);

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

            // The rate each frame actually arrived at. On a fixed panel they are all one number;
            // on a variable-rate panel they are not, and the spread is what says so.
            var seen = Frames
                .Select(f => f > 0 ? (int)Math.Round(1000.0 / f) : 0)
                .Where(hz => hz > 1 && hz <= HighestBelievable)
                .GroupBy(hz => hz)
                .OrderByDescending(g => g.Count())
                .Take(3)
                .Select(g => $"{g.Key}Hz x{g.Count()}");

            var rateNote = RequestedRate > 1 && RequestedRate != CurrentRate
                ? $"requested {RequestedRate}Hz, in effect {CurrentRate}Hz"
                : $"{CurrentRate}Hz";

            // The count over budget comes first because that is the pass condition: zero frames
            // over the budget is a locked panel, and everything after it only says by how much.
            var line = string.Format(
                "{0}: {1} over {2:0.0}ms ({3}) - {4}; median {5:0.0}ms, p95 {6:0.0}ms, worst {7:0.0}ms, {8} over {9:0.0}ms, {10} frames; rates seen {11}",
                _label, over, Budget, rateNote, over == 0 ? "locked" : "stutter",
                median, p95, worst, overHalf, Half, Frames.Count,
                seen.Any() ? string.Join(", ", seen) : "unknown");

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
            var display = $"Display: {CurrentRate}Hz in effect" +
                          (RequestedRate > 1 && RequestedRate != CurrentRate ? $", {RequestedRate}Hz offered and refused" : "") +
                          $", a frame has {Budget:0.0}ms";

            return Measured.Count == 0
                ? ""
                : display + Environment.NewLine +
                  string.Join(Environment.NewLine, Measured.OrderBy(p => p.Key).Select(p => p.Value));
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

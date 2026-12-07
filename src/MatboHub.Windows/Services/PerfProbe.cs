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
/// The budget comes from the rate Windows is set to, read from the display's own current mode
/// (the number the display settings page shows), not from a rate written into this file. The
/// app never changes the display: it reads what the system is set to and measures against that,
/// and the panel's highest offered rate is printed beside it as information only.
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

    /// <summary>Ask for the mode list instead of one mode.</summary>
    private const int EnumerateCurrent = -1;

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

    /// <summary>True when the rate came from the display Windows is set to, not from a fallback.</summary>
    public static bool FromSystem { get; private set; }

    /// <summary>
    /// Reads the rate the system is set to and uses it as the budget. Nothing is changed: the
    /// resolution, the bit depth, the position and the rate all stay exactly as the user left
    /// them. The highest rate the panel offers at that resolution is read as well, so a panel
    /// that could run faster than it is set to says so in the line, but the measurement always
    /// follows the system, because that is what the frames are actually drawn at.
    /// </summary>
    public static void ReadRefreshRate(IntPtr hwnd)
    {
        try
        {
            var current = Current();
            if (current is null)
            {
                FromSystem = false;
                Log.Warn($"Perf: Windows did not report a display mode, measuring at {CurrentRate}Hz");
                return;
            }

            var inUse = current.Value;
            if (inUse.DisplayFrequency > 1)
            {
                CurrentRate = inUse.DisplayFrequency;
                FromSystem = true;
            }
            else
            {
                FromSystem = false;
                Log.Warn($"Perf: the display mode reports no rate, measuring at {CurrentRate}Hz");
            }

            var best = HighestMode(inUse);
            if (best > 1) RequestedRate = best;

            Log.Info(best > 1 && best != CurrentRate
                ? $"Perf: the system is set to {CurrentRate}Hz, the panel offers up to {best}Hz at this resolution, measuring at {CurrentRate}Hz"
                : $"Perf: the system is set to {CurrentRate}Hz, measuring at {CurrentRate}Hz");
        }
        catch (Exception ex)
        {
            FromSystem = false;
            Log.Warn($"Perf: the display rate could not be read, measuring at {CurrentRate}Hz ({ex.Message})");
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

            var line = PerfLine.Describe(_label, Frames, RequestedRate, CurrentRate);

            Measured[_label] = line;
            Log.Info("Perf " + line);
            WriteFile();

            // The line is written here and nowhere else. Whether it travels is decided in
            // PerfReport, once a launch and off this path, so a scroll can only ever set a flag.
            PerfReport.Note(line, Frames.Count(f => f > PerfLine.Budget(CurrentRate)) > 0);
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
            var display = FromSystem
                ? $"Display: {CurrentRate}Hz from the system" +
                  (RequestedRate > 1 && RequestedRate != CurrentRate ? $", the panel offers up to {RequestedRate}Hz" : "") +
                  $", a frame has {Budget:0.0}ms"
                : $"Display: Windows reported no rate, measuring at {CurrentRate}Hz, a frame has {Budget:0.0}ms";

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

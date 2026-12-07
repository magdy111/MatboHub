using System;
using System.Collections.Generic;
using System.Linq;

namespace MatboHub.Services;

/// <summary>
/// The one line a frame measurement prints. Kept apart from the measuring so it can be read
/// and tested without a compositor: the probe itself can only run on a real display.
///
/// The count over budget comes first because that is the pass condition - zero frames over the
/// budget is a locked panel, and everything after it only says by how much. Both the rate that
/// was asked for and the rate that is in effect are printed, because a panel that refuses the
/// rate it was asked for is the finding, not a detail.
/// </summary>
public static class PerfLine
{
    /// <summary>Anything above this is a driver reporting nonsense, not a panel.</summary>
    public const uint HighestBelievable = 500;

    /// <summary>The time a frame has, from the rate the display is actually in.</summary>
    public static double Budget(uint rate) => 1000.0 / (rate > 1 ? rate : 60);

    /// <summary>Two frames dropped in a row: the point where a scroll reads as a hitch.</summary>
    public static double Half(uint rate) => Budget(rate) * 2;

    /// <summary>
    /// Frames in milliseconds, the requested and in-effect rates, one line. Fewer than ten
    /// frames is not a measurement and the caller never asks for one.
    /// </summary>
    public static string Describe(string label, IReadOnlyList<double> frames, uint requested, uint current)
    {
        var rate = current > 1 ? current : 60;
        var budget = Budget(rate);
        var half = Half(rate);

        var sorted = frames.OrderBy(f => f).ToList();
        var median = sorted[sorted.Count / 2];
        var p95 = sorted[Math.Min(sorted.Count - 1, (int)Math.Round(sorted.Count * 0.95))];
        var worst = sorted[sorted.Count - 1];
        var over = frames.Count(f => f > budget);
        var overHalf = frames.Count(f => f > half);

        // The rate each frame actually arrived at. On a fixed panel they are all one number;
        // on a variable-rate panel they are not, and the spread is what says so.
        var seen = frames
            .Select(f => f > 0 ? (int)Math.Round(1000.0 / f) : 0)
            .Where(hz => hz > 1 && hz <= HighestBelievable)
            .GroupBy(hz => hz)
            .OrderByDescending(g => g.Count())
            .Take(3)
            .Select(g => $"{g.Key}Hz x{g.Count()}");

        var rateNote = requested > 1 && requested != rate
            ? $"the system is set to {rate}Hz, the panel offers up to {requested}Hz"
            : $"{rate}Hz";

        return string.Format(
            "{0}: {1} over {2:0.0}ms ({3}) - {4}; median {5:0.0}ms, p95 {6:0.0}ms, worst {7:0.0}ms, {8} over {9:0.0}ms, {10} frames; rates seen {11}",
            label, over, budget, rateNote, over == 0 ? "locked" : "stutter",
            median, p95, worst, overHalf, half, frames.Count,
            seen.Any() ? string.Join(", ", seen) : "unknown");
    }
}

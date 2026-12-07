namespace HubLogic;

/// <summary>
/// The frame summary. A CI machine has no compositor to measure, so what is proved here is the
/// counting and the words: the pass condition, the two rates, and the spread a variable-rate
/// panel would show.
/// </summary>
public static class PerfLineTests
{
    public static void All()
    {
        T.Run("perf: a locked 60Hz scroll says locked and counts nothing over budget", () =>
        {
            var frames = Enumerable.Repeat(16.6, 120).ToList();
            var line = MatboHub.Services.PerfLine.Describe("scroll", frames, 60, 60);

            T.True(line.StartsWith("scroll: 0 over 16.7ms"), line);
            T.True(line.Contains("(60Hz)"), line);
            T.True(line.Contains("- locked;"), line);
            T.True(line.Contains("120 frames"), line);
            T.True(line.Contains("rates seen 60Hz x120"), line);
        });

        T.Run("perf: one frame over the budget is a stutter, not a rounding error", () =>
        {
            var frames = Enumerable.Repeat(16.6, 99).Append(40.0).ToList();
            var line = MatboHub.Services.PerfLine.Describe("scroll", frames, 60, 60);

            T.True(line.StartsWith("scroll: 1 over 16.7ms"), line);
            T.True(line.Contains("- stutter;"), line);
            T.True(line.Contains("1 over 33.3ms"), line);
            T.True(line.Contains("worst 40.0ms"), line);
        });

        T.Run("perf: the budget follows the rate in effect, not the rate asked for", () =>
        {
            // The system is set to 144Hz and the panel offers 240: the budget has to be 6.9ms,
            // because 144 is the rate the frames are drawn at.
            var frames = Enumerable.Repeat(6.9, 50).ToList();
            var line = MatboHub.Services.PerfLine.Describe("navigation", frames, 240, 144);

            T.True(line.Contains("over 6.9ms"), line);
            T.True(line.Contains("(the system is set to 144Hz, the panel offers up to 240Hz)"), line);
            T.True(line.Contains("- locked;"), line);
        });

        T.Run("perf: a variable-rate panel shows the rates it actually ran at", () =>
        {
            var frames = new List<double>();
            for (var i = 0; i < 60; i++) frames.Add(1000.0 / 120);
            for (var i = 0; i < 30; i++) frames.Add(1000.0 / 60);
            for (var i = 0; i < 5; i++) frames.Add(1000.0 / 30);

            var line = MatboHub.Services.PerfLine.Describe("scroll", frames, 120, 120);

            T.True(line.Contains("120Hz x60"), line);
            T.True(line.Contains("60Hz x30"), line);
        });

        T.Run("perf: a display that reports nothing believable still gets a 60Hz budget", () =>
        {
            var frames = Enumerable.Repeat(16.6, 20).ToList();
            var line = MatboHub.Services.PerfLine.Describe("scroll", frames, 0, 0);

            T.True(line.Contains("over 16.7ms"), line);
            T.True(line.Contains("(60Hz)"), line);
        });
    }
}

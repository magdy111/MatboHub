using MatboHub.Services;

namespace HubLogic;

// The safe-start marker: a start that dies before its first frame leaves the file behind, and the
// next start uses it once. Nothing here may depend on a process being readable.
public static class SafeStartTests
{
    public static void All()
    {
        T.Run("a clean machine has nothing to fall back from", () =>
        {
            T.True(!SafeStartRules.Decide(false, false, 0), "no marker");
        });

        T.Run("a marker left by a run that died means the next start draws on the CPU", () =>
        {
            T.True(SafeStartRules.Decide(true, markerProcessAlive: false, markerAgeSeconds: 5), "dead process");
            T.True(SafeStartRules.Decide(true, markerProcessAlive: false, markerAgeSeconds: 86400), "dead process, a day later");
        });

        T.Run("a copy that is still starting is not a failure", () =>
        {
            T.True(!SafeStartRules.Decide(true, markerProcessAlive: true, markerAgeSeconds: 3), "3 s in");
            T.True(!SafeStartRules.Decide(true, markerProcessAlive: true, markerAgeSeconds: 59), "59 s in");
        });

        T.Run("a live marker older than the grace is a stuck start", () =>
        {
            T.True(SafeStartRules.Decide(true, markerProcessAlive: true, markerAgeSeconds: 61), "61 s in");
        });

        T.Run("the marker is one file, in the data folder", () =>
        {
            T.Eq("starting.json", SafeStart.MarkerName, "name");
            T.True(SafeStart.MarkerPath.EndsWith("starting.json", StringComparison.Ordinal), "path");
            T.True(SafeStart.MarkerPath.StartsWith(Log.DataDirectory, StringComparison.Ordinal), "inside the data folder");
        });
    }
}

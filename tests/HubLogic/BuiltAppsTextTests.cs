using MatboHub.Services;

namespace HubLogic;

// Audit finding 1: the Apps page listed no built apps.
public static class BuiltAppsTextTests
{
    public static void All()
    {
        T.Run("a built app's line carries its version and the time", () =>
        {
            var line = BuiltAppsText.Line("1.2.0", "2026-12-05T20:10:00Z");
            T.True(line.StartsWith("1.2.0"), "version first");
            T.True(line.Contains("2026-12-05"), "date shown");
        });
        T.Run("a missing or unreadable time leaves just the version", () =>
        {
            T.Eq("1.2.0", BuiltAppsText.Line("1.2.0", ""), "empty time");
            T.Eq("1.2.0", BuiltAppsText.Line("1.2.0", "not a date"), "bad time");
            T.Eq("", BuiltAppsText.Line("", ""), "nothing");
        });
    }
}

using MatboHub.Services;

namespace HubLogic;

// Audit finding 7: the release-page button opened the newest release of any app.
public static class ReleasePagesTests
{
    public static void All()
    {
        T.Run("the page is filtered to the app's own tags", () =>
        {
            T.Eq("https://github.com/o/r/releases?q=matbo-hub-v&expanded=true", ReleasePages.For("o/r", "matbo-hub"), "hub");
            T.True(ReleasePages.For("o/r", "video-assets").Contains("q=video-assets-v"), "video assets");
            T.True(!ReleasePages.For("o/r", "transfer").Contains("/latest"), "never /latest");
        });
        T.Run("no app id gives the plain releases list, no repo gives nothing", () =>
        {
            T.Eq("https://github.com/o/r/releases", ReleasePages.For("o/r", ""), "no id");
            T.Eq("", ReleasePages.For("", "transfer"), "no repo");
        });
    }
}

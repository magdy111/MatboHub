using System;

namespace MatboHub.Services;

/// <summary>
/// The release page to send a person to for one app. Every app lives in the same repository,
/// so /releases/latest is whichever app was released last, not the app they were looking at.
/// The releases list filtered by the app's own tag prefix (video-assets-v, matbo-hub-v) is.
/// </summary>
public static class ReleasePages
{
    public static string For(string repo, string appId)
    {
        if (string.IsNullOrWhiteSpace(repo)) return "";
        var id = (appId ?? "").Trim();
        if (id.Length == 0) return $"https://github.com/{repo}/releases";
        return $"https://github.com/{repo}/releases?q={Uri.EscapeDataString(id + "-v")}&expanded=true";
    }
}

using System;
using System.Collections.Generic;

namespace MatboHub.Services;

/// <summary>
/// One app whose next build comes from a branch instead of a folder he has to point at.
///
/// The list lives in the build that reaches him, not in a field on his screen: he said he does
/// not want to open the Builder and drive it. A source names the app id it updates, so a build
/// from the branch is a new version of that app and never a second app beside it.
/// </summary>
public sealed class BuildSource
{
    /// <summary>The app id this branch updates, such as "transfer".</summary>
    public string Id { get; init; } = "";

    /// <summary>owner/name on GitHub.</summary>
    public string Repo { get; init; } = "";

    public string Branch { get; init; } = "";

    /// <summary>The project folder inside the repository.</summary>
    public string Path { get; init; } = "";
}

public static class BuildSources
{
    /// <summary>Every branch the Builder watches, checked when the Hub opens and every five minutes.</summary>
    public static IReadOnlyList<BuildSource> All { get; } = new[]
    {
        new BuildSource
        {
            Id = "transfer",
            Repo = "magdy111/MatboHub",
            Branch = "feat/transfer-native",
            Path = "src/Transfer.Native"
        }
    };
}

namespace MatboHub.Models;

/// <summary>
/// One project the Builder knows how to build. A project is a folder plus the answer to
/// "how is this built and what do I take from the result"; everything else has a default.
/// </summary>
public sealed class BuildProject
{
    public string Folder { get; set; } = "";
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string IconPath { get; set; } = "";
    public string Version { get; set; } = "";
    public string BuildCommand { get; set; } = "";
    public string WorkingDirectory { get; set; } = "";
    public string OutputDirectory { get; set; } = "";
    public string ExeName { get; set; } = "";
    public bool LaunchAfterInstall { get; set; } = true;

    /// <summary>True when nothing in the project said how to build it and the .NET default was used.</summary>
    public bool UsedDotNetDefault { get; set; }

    /// <summary>The target framework of a .NET project, such as net8.0, when it is known.</summary>
    public string Framework { get; set; } = "";

    public string AddedAt { get; set; } = "";

    /// <summary>
    /// The branch commit this project was last built from. Empty for a project he pointed at a
    /// folder: there is no branch behind it to watch.
    /// </summary>
    public string LastCommit { get; set; } = "";
}

/// <summary>What a failed build leaves behind, so the failure row can say what happened.</summary>
public sealed class BuildFailure
{
    public string ProjectId { get; set; } = "";
    public string ProjectName { get; set; } = "";
    public string Step { get; set; } = "";
    public string Message { get; set; } = "";
    public string LogPath { get; set; } = "";
    public string At { get; set; } = "";
    public string Duration { get; set; } = "";
}

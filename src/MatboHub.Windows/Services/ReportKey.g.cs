namespace MatboHub.Services;

/// <summary>
/// The key the Worker checks on a report. It is not in the repository: the release workflow
/// writes this file from the REPORT_KEY Actions secret before it compiles, so the value lives
/// in one place that is not public, and both shells are built with the same one.
///
/// Empty here means a build made without the secret: reports by server are off and the report
/// goes to the browser instead. That is the honest state of a build nobody gave a key to.
/// </summary>
internal static class ReportKeyStore
{
    public const string Key = "";
}

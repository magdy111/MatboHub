namespace ProjectArchiver.Core;

/// <summary>
/// The key the log worker checks on a report. It is not in the repository: the release workflow
/// writes this file from the REPORT_KEY secret before it builds, the same way the Hub and the
/// Electron build do. Empty means a build nobody gave a key to, and then a report stays on this
/// machine instead of being posted and refused.
/// </summary>
internal static class ReportKeyValue
{
    internal const string Key = "";
}

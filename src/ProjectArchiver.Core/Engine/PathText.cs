using System.Text.RegularExpressions;

namespace ProjectArchiver.Core;

/// <summary>
/// Project files hold the paths of the machine that wrote them, which is usually not this one:
/// a Premiere project made on Windows carries C:\ paths even when it is opened on a Mac. So the
/// file name of a stored path is worked out from the text, not with this machine's separator.
/// </summary>
public static class PathText
{
    private static readonly Regex WindowsRoot = new(@"^[A-Za-z]:[\\/]|^\\\\", RegexOptions.Compiled);

    public static bool IsWindowsPath(string p) => WindowsRoot.IsMatch(p);

    public static string BaseName(string p)
    {
        if (IsWindowsPath(p) || p.Contains('\\'))
        {
            var parts = p.Split('\\', '/');
            return parts[^1];
        }
        return Path.GetFileName(p);
    }
}

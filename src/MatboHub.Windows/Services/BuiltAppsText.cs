using System;
using System.Globalization;

namespace MatboHub.Services;

/// <summary>The one line a built app gets in the Apps list: its version, and when it was built.</summary>
public static class BuiltAppsText
{
    public static string Line(string version, string builtAt)
    {
        var v = (version ?? "").Trim();
        var when = "";
        if (!string.IsNullOrWhiteSpace(builtAt) &&
            DateTime.TryParse(builtAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at))
        {
            when = at.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        }

        if (v.Length == 0) return when;
        return when.Length == 0 ? v : v + "  \u00B7  " + when;
    }
}

namespace ProjectArchiver.Services;

/// <summary>Byte counts the way a person reads them: one decimal place, and the same units the pages use.</summary>
public static class Sizes
{
    public static string Of(long bytes)
    {
        if (bytes >= 1_000_000_000) return (bytes / 1_000_000_000.0).ToString("0.0") + " GB";
        if (bytes >= 1_000_000) return (bytes / 1_000_000.0).ToString("0.0") + " MB";
        if (bytes >= 1_000) return (bytes / 1_000.0).ToString("0") + " KB";
        return bytes + " B";
    }
}

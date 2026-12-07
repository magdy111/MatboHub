namespace VideoAssets.Services
{
    /// <summary>
    /// A project name is whatever its folder is called, so it can hold characters a file
    /// name cannot, or a reserved device name. The export name is cleaned before it
    /// reaches the save dialog, which otherwise offers a name Windows refuses.
    /// </summary>
    public static class FileNames
    {
        private static readonly string[] Reserved = { "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "LPT1", "LPT2", "LPT3" };

        public static string SafeName(string? name, string fallback = "project")
        {
            if (string.IsNullOrWhiteSpace(name)) return fallback;
            var bad = System.IO.Path.GetInvalidFileNameChars();
            var sb = new System.Text.StringBuilder(name!.Length);
            foreach (var ch in name)
                sb.Append(ch == '/' || ch == '\\' || System.Array.IndexOf(bad, ch) >= 0 ? '-' : ch);

            var s = sb.ToString().Trim().TrimEnd('.');
            if (s.Length == 0) return fallback;
            if (System.Array.Exists(Reserved, r => string.Equals(r, s, System.StringComparison.OrdinalIgnoreCase))) s = "_" + s;
            return s.Length > 120 ? s.Substring(0, 120).TrimEnd('.', ' ') : s;
        }
    }
}

namespace MatboHub.Services;

/// <summary>
/// A hash that gives the same answer in every launch.
///
/// String.GetHashCode is salted per process in .NET, so anything coloured or glyphed from it
/// came out different every time the Hub started: two launches drew the same app in two
/// different colours, and the same app could change colour between captures. FNV-1a over the
/// text depends only on the text, so an app keeps its colour on every launch, on every machine
/// and in every capture, which is what a fixed look has to mean.
/// </summary>
public static class StableHash
{
    /// <summary>A positive 32-bit hash of <paramref name="text"/>, the same value every time.</summary>
    public static int Of(string text)
    {
        unchecked
        {
            var hash = 2166136261u;
            foreach (var c in text)
            {
                hash ^= c;
                hash *= 16777619u;
            }
            return (int)(hash & 0x7FFFFFFF);
        }
    }
}

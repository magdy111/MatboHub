using System.Text;
using System.Text.RegularExpressions;

namespace ProjectArchiver.Core;

/// <summary>One element of a project file's XML: a name, its attributes, its children and its text.</summary>
public sealed class XmlElement
{
    public required string Name { get; init; }
    public Dictionary<string, string> Attrs { get; } = new(StringComparer.Ordinal);
    public List<XmlElement> Children { get; } = new();
    public string Text { get; set; } = "";
    public XmlElement? Parent { get; init; }

    /// <summary>The attribute's value, or an empty string when the element does not carry it.</summary>
    public string Attr(string name) => Attrs.TryGetValue(name, out var v) ? v : "";
}

/// <summary>
/// The parser the Electron build carries, ported as it stands: elements, attributes and text,
/// and nothing else. Premiere's own files are the only thing it is asked to read, and a real XML
/// library would refuse the ones that are nearly-but-not-quite well formed and this one reads
/// today. Where the two could differ the old behaviour is kept on purpose, so a project that
/// opens in the old build opens in this one.
/// </summary>
public static class MiniXml
{
    private static readonly Regex AttrPattern =
        new(@"([^\s=]+)\s*=\s*(""([^""]*)""|'([^']*)')", RegexOptions.Compiled);

    private static readonly Regex NamePattern = new(@"^([^\s/>]+)", RegexOptions.Compiled);

    private static readonly Regex EntityPattern =
        new(@"&(lt|gt|amp|quot|apos|#\d+|#x[0-9a-fA-F]+);", RegexOptions.Compiled);

    public static XmlElement Parse(string xml)
    {
        var root = new XmlElement { Name = "#root" };
        var cur = root;
        int i = 0, n = xml.Length;

        while (i < n)
        {
            int lt = xml.IndexOf('<', i);
            if (lt < 0) break;
            if (lt > i && !ReferenceEquals(cur, root)) cur.Text += xml.Substring(i, lt - i);

            if (StartsAt(xml, lt, "<!--"))
            {
                int end = xml.IndexOf("-->", lt, StringComparison.Ordinal);
                if (end < 0) break;
                i = end + 3;
                continue;
            }
            if (StartsAt(xml, lt, "<![CDATA["))
            {
                int end = xml.IndexOf("]]>", lt, StringComparison.Ordinal);
                if (end < 0) break;
                cur.Text += xml.Substring(lt + 9, end - (lt + 9));
                i = end + 3;
                continue;
            }
            if (lt + 1 < n && (xml[lt + 1] == '?' || xml[lt + 1] == '!'))
            {
                int end = xml.IndexOf('>', lt);
                if (end < 0) break;
                i = end + 1;
                continue;
            }

            int gt = xml.IndexOf('>', lt);
            if (gt < 0) break;

            if (xml[lt + 1] == '/')
            {
                cur = cur.Parent ?? root;
                i = gt + 1;
                continue;
            }

            string body = xml.Substring(lt + 1, gt - lt - 1);
            bool selfClosing = body.EndsWith("/", StringComparison.Ordinal);
            if (selfClosing) body = body.Substring(0, body.Length - 1);

            var nameMatch = NamePattern.Match(body);
            if (!nameMatch.Success) { i = gt + 1; continue; }

            var el = new XmlElement { Name = nameMatch.Groups[1].Value, Parent = cur };
            string rest = body.Substring(nameMatch.Length);
            foreach (Match a in AttrPattern.Matches(rest))
            {
                string value = a.Groups[3].Success ? a.Groups[3].Value : a.Groups[4].Value;
                el.Attrs[a.Groups[1].Value] = Unescape(value);
            }
            cur.Children.Add(el);
            if (!selfClosing) cur = el;
            i = gt + 1;
        }

        foreach (var el in Walk(root)) el.Text = Unescape(el.Text);
        return root;
    }

    public static IEnumerable<XmlElement> Walk(XmlElement e)
    {
        yield return e;
        foreach (var c in e.Children)
            foreach (var d in Walk(c))
                yield return d;
    }

    public static XmlElement? Child(XmlElement e, string name)
    {
        foreach (var c in e.Children) if (c.Name == name) return c;
        return null;
    }

    public static string Unescape(string s)
    {
        if (s.IndexOf('&') < 0) return s;
        return EntityPattern.Replace(s, m =>
        {
            string g = m.Groups[1].Value;
            switch (g)
            {
                case "lt": return "<";
                case "gt": return ">";
                case "amp": return "&";
                case "quot": return "\"";
                case "apos": return "'";
            }
            try
            {
                int cp = g[1] == 'x'
                    ? Convert.ToInt32(g.Substring(2), 16)
                    : int.Parse(g.Substring(1));
                return char.ConvertFromUtf32(cp);
            }
            catch { return m.Value; }
        });
    }

    private static bool StartsAt(string s, int at, string what) =>
        at + what.Length <= s.Length && string.CompareOrdinal(s, at, what, 0, what.Length) == 0;
}

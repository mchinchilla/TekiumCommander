using System.Net;
using System.Text;

namespace Tekium.Commander.Plugin.MarkdownViewer;

/// <summary>
/// What raw HTML in a document says, without its tags (docs/adr/0051): the viewer is not a browser. A comment says
/// nothing, <c>&lt;br&gt;</c> and block tags break the line (a line break in the source does not), a picture is its
/// <c>alt</c> text. Entities are decoded.
/// </summary>
internal static class HtmlText
{
    private static readonly string[] BlockTags = ["p", "div", "br", "li", "tr", "h1", "h2", "h3", "h4", "h5", "h6", "table", "ul", "ol", "blockquote", "pre", "hr"];

    public static string Strip(string html)
    {
        var text = new StringBuilder(html.Length);
        int i = 0;
        while (i < html.Length)
        {
            if (html.AsSpan(i).StartsWith("<!--", StringComparison.Ordinal))
            {
                int close = html.IndexOf("-->", i + 4, StringComparison.Ordinal);
                i = close < 0 ? html.Length : close + 3;
                continue;
            }

            if (html[i] == '<')
            {
                int close = html.IndexOf('>', i + 1, StringComparison.Ordinal);
                if (close < 0)
                {
                    text.Append(html.AsSpan(i));
                    break;
                }

                Tag(html.AsSpan(i + 1, close - i - 1), text);
                i = close + 1;
                continue;
            }

            // A line break in HTML's source is a space: only <br> and block tags break the line.
            text.Append(html[i] is '\n' or '\r' ? ' ' : html[i]);
            i++;
        }

        return Tidy(WebUtility.HtmlDecode(text.ToString()));
    }

    /// <summary>
    /// What the block's first tag says of its shape, as READMEs use it: <c>&lt;h1 align="center"&gt;</c> is a centred
    /// title.
    /// </summary>
    /// <returns>1 to 6 for a heading tag, else 0; and whether it asks to be centred.</returns>
    public static (int Heading, bool Centered) Shape(string html)
    {
        ReadOnlySpan<char> block = html.AsSpan().TrimStart();
        int close = block.IndexOf('>');
        if (block.Length < 2 || block[0] != '<' || close < 0)
        {
            return (0, false);
        }

        ReadOnlySpan<char> tag = block[1..close];
        int heading = tag.Length >= 2 && tag[0] is 'h' or 'H' && tag[1] is >= '1' and <= '6' && (tag.Length == 2 || !char.IsLetterOrDigit(tag[2])) ? tag[1] - '0' : 0;
        return (heading, Attribute(tag, "align").Equals("center", StringComparison.OrdinalIgnoreCase));
    }

    private static void Tag(ReadOnlySpan<char> tag, StringBuilder text)
    {
        ReadOnlySpan<char> name = tag.TrimStart('/');
        int end = name.IndexOfAny(" \t\r\n/");
        name = end < 0 ? name : name[..end];
        if (name.Equals("img", StringComparison.OrdinalIgnoreCase))
        {
            text.Append(Attribute(tag, "alt"));
            return;
        }

        foreach (string block in BlockTags)
        {
            if (name.Equals(block, StringComparison.OrdinalIgnoreCase))
            {
                text.Append('\n');
                return;
            }
        }
    }

    private static ReadOnlySpan<char> Attribute(ReadOnlySpan<char> tag, string attribute)
    {
        int at = tag.IndexOf(attribute + "=", StringComparison.OrdinalIgnoreCase);
        if (at < 0)
        {
            return [];
        }

        ReadOnlySpan<char> value = tag[(at + attribute.Length + 1)..];
        if (value.Length > 0 && value[0] is '"' or '\'')
        {
            char quote = value[0];
            value = value[1..];
            int close = value.IndexOf(quote);
            return close < 0 ? value : value[..close];
        }

        int space = value.IndexOfAny(" \t>/");
        return space < 0 ? value : value[..space];
    }

    /// <summary>Spaces inside each line collapsed, blank lines gone: HTML's whitespace is layout, not content.</summary>
    private static string Tidy(string text)
    {
        var tidy = new StringBuilder(text.Length);
        foreach (string line in text.Split('\n'))
        {
            bool space = false;
            int start = tidy.Length;
            foreach (char c in line.AsSpan().Trim())
            {
                if (char.IsWhiteSpace(c))
                {
                    space = true;
                    continue;
                }

                if (space && tidy.Length > start)
                {
                    tidy.Append(' ');
                }

                space = false;
                tidy.Append(c);
            }

            if (tidy.Length > start)
            {
                tidy.Append('\n');
            }
        }

        return tidy.ToString().TrimEnd('\n');
    }
}

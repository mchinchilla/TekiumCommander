using System.Text;
using System.Xml;
using Tekium.Commander.Plugin.Ooxml;

namespace Tekium.Commander.Plugin.XlsxViewer;

/// <summary>The text of a shared string (<c>si</c>) or an inline one (<c>is</c>): plain or in runs, without phonetic guides.</summary>
internal static class CellText
{
    public static string Read(XmlReader reader)
    {
        if (reader.IsEmptyElement)
        {
            return string.Empty;
        }

        string? single = null;
        StringBuilder? several = null;
        int depth = reader.Depth;
        while (OoxmlReading.NextChild(reader, depth))
        {
            switch (reader.LocalName)
            {
                case "t":
                    Append(OoxmlReading.Text(reader), ref single, ref several);
                    break;
                case "r":
                    int runDepth = reader.Depth;
                    if (!reader.IsEmptyElement)
                    {
                        while (OoxmlReading.NextChild(reader, runDepth))
                        {
                            if (reader.LocalName == "t")
                            {
                                Append(OoxmlReading.Text(reader), ref single, ref several);
                            }
                            else
                            {
                                OoxmlReading.Skip(reader);
                            }
                        }
                    }

                    break;
                default:
                    OoxmlReading.Skip(reader);   // rPh, phoneticPr: reading aids for East Asian text, not the text
                    break;
            }
        }

        return Unescape(several?.ToString() ?? single ?? string.Empty);
    }

    /// <summary>
    /// Characters XML cannot hold are written <c>_xHHHH_</c> (a carriage return is <c>_x000D_</c>); a literal
    /// <c>_x</c> is itself escaped as <c>_x005F_</c>.
    /// </summary>
    internal static string Unescape(string text)
    {
        int at = text.IndexOf("_x", StringComparison.Ordinal);
        if (at < 0)
        {
            return text;
        }

        var unescaped = new StringBuilder(text.Length);
        int start = 0;
        while (at >= 0)
        {
            if (at + 7 <= text.Length && text[at + 6] == '_'
                && ushort.TryParse(text.AsSpan(at + 2, 4), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out ushort code))
            {
                unescaped.Append(text, start, at - start).Append((char)code);
                start = at + 7;
                at = text.IndexOf("_x", start, StringComparison.Ordinal);
            }
            else
            {
                at = text.IndexOf("_x", at + 2, StringComparison.Ordinal);
            }
        }

        return unescaped.Append(text, start, text.Length - start).ToString();
    }

    private static void Append(string text, ref string? single, ref StringBuilder? several)
    {
        if (single is null)
        {
            single = text;
        }
        else
        {
            several ??= new StringBuilder(single);
            several.Append(text);
        }
    }
}

using System.Globalization;
using System.Text;
using System.Xml;

namespace Tekium.Commander.Plugin.DocxViewer;

/// <summary>
/// Walking a part with <see cref="XmlReader"/>. Every method that handles an element consumes it: it leaves the reader
/// on that element's end (or on the element itself when it is empty), so a loop over <see cref="NextChild"/> goes on
/// from the right place.
/// </summary>
internal static class OoxmlReading
{
    /// <summary>No DTDs (they expand entities), no resolver, nothing past a quarter of a billion characters.</summary>
    internal static readonly XmlReaderSettings Settings = new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        IgnoreComments = true,
        IgnoreProcessingInstructions = true,
        IgnoreWhitespace = false,
        MaxCharactersInDocument = 256L * 1024 * 1024,
        CloseInput = true,
    };

    /// <summary>
    /// Moves to the next child element of the element at <paramref name="parentDepth"/>; false at its end. Call it only
    /// after checking the parent is not empty.
    /// </summary>
    internal static bool NextChild(XmlReader reader, int parentDepth)
    {
        while (reader.Read())
        {
            if (reader.Depth <= parentDepth)
            {
                return false;
            }

            if (reader.NodeType == XmlNodeType.Element)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Consumes the element the reader is on, whatever it holds.</summary>
    internal static void Skip(XmlReader reader)
    {
        if (reader.IsEmptyElement)
        {
            return;
        }

        int depth = reader.Depth;
        while (reader.Read() && reader.Depth > depth)
        {
        }
    }

    /// <summary>Consumes the element and returns the text in it, whitespace included (<c>w:t</c> keeps its spaces).</summary>
    internal static string Text(XmlReader reader)
    {
        if (reader.IsEmptyElement)
        {
            return string.Empty;
        }

        int depth = reader.Depth;
        string? single = null;
        StringBuilder? several = null;
        while (reader.Read() && reader.Depth > depth)
        {
            if (reader.NodeType is XmlNodeType.Text or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace or XmlNodeType.CDATA)
            {
                if (single is null)
                {
                    single = reader.Value;
                }
                else
                {
                    several ??= new StringBuilder(single);
                    several.Append(reader.Value);
                }
            }
        }

        return several?.ToString() ?? single ?? string.Empty;
    }

    /// <summary>Whether the element is in the main Word namespace, transitional or strict.</summary>
    internal static bool IsWord(XmlReader reader) =>
        reader.NamespaceURI is OoxmlNames.Word or OoxmlNames.WordStrict;

    /// <summary>Whether the element is the Word element <paramref name="localName"/>.</summary>
    internal static bool IsWord(XmlReader reader, string localName) => reader.LocalName == localName && IsWord(reader);

    /// <summary>An attribute by its local name, whatever its namespace (Word writes <c>w:val</c>; some writers drop the prefix).</summary>
    internal static string? Attribute(XmlReader reader, string localName)
    {
        if (!reader.HasAttributes)
        {
            return null;
        }

        string? value = null;
        while (reader.MoveToNextAttribute())
        {
            if (reader.LocalName == localName)
            {
                value = reader.Value;
                break;
            }
        }

        reader.MoveToElement();
        return value;
    }

    /// <summary>A relationship id (<c>r:id</c>, <c>r:embed</c>): only in the relationships namespace.</summary>
    internal static string? RelationshipAttribute(XmlReader reader, string localName)
    {
        if (!reader.HasAttributes)
        {
            return null;
        }

        string? value = null;
        while (reader.MoveToNextAttribute())
        {
            if (reader.LocalName == localName && reader.NamespaceURI is OoxmlNames.Relationships or OoxmlNames.RelationshipsStrict)
            {
                value = reader.Value;
                break;
            }
        }

        reader.MoveToElement();
        return value;
    }

    /// <summary>An on/off property: present means on, unless its value says off.</summary>
    internal static bool OnOff(XmlReader reader) =>
        Attribute(reader, "val") is not ("0" or "false" or "off");

    /// <summary>An on/off attribute: on when it says so.</summary>
    internal static bool OnOffAttribute(XmlReader reader, string localName) =>
        Attribute(reader, localName) is "1" or "true" or "on";

    /// <summary>An integer attribute; null when absent or not a number.</summary>
    internal static int? Integer(XmlReader reader, string localName) =>
        int.TryParse(Attribute(reader, localName), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : null;

    /// <summary>A size attribute that may carry a fraction (strict writes some sizes as decimals); null when absent.</summary>
    internal static double? Number(XmlReader reader, string localName) =>
        double.TryParse(Attribute(reader, localName), NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value : null;
}

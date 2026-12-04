using System.Xml;

namespace Tekium.Commander.Plugin.XlsxViewer;

/// <summary>The shared strings part: the text of text cells, which name it by index.</summary>
internal static class SharedStrings
{
    /// <summary>Past this many strings the workbook is not shown: as many as the cells a viewer holds.</summary>
    internal const int MaxStrings = 4_000_000;

    /// <summary>The strings in order; null when there are more than <see cref="MaxStrings"/>.</summary>
    public static List<string>? Read(XmlReader reader)
    {
        var strings = new List<string>();
        while (reader.Read())
        {
            if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "si" || !SheetNames.IsIn(reader))
            {
                continue;
            }

            if (strings.Count == MaxStrings)
            {
                return null;
            }

            strings.Add(CellText.Read(reader));
        }

        return strings;
    }
}

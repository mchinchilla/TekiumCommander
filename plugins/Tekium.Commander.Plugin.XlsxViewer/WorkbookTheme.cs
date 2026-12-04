using System.Globalization;
using System.Xml;
using Tekium.Commander.Plugin.Ooxml;

namespace Tekium.Commander.Plugin.XlsxViewer;

/// <summary>The theme's twelve colours, which cells name by index (<c>theme="4"</c>).</summary>
internal static class WorkbookTheme
{
    /// <summary>The Office theme's, for a workbook without a theme part, in the order cells name them.</summary>
    internal static readonly uint[] Default =
    [
        0xFFFFFF, 0x000000, 0xE7E6E6, 0x44546A,
        0x4472C4, 0xED7D31, 0xA5A5A5, 0xFFC000, 0x5B9BD5, 0x70AD47,
        0x0563C1, 0x954F72,
    ];

    /// <summary>
    /// Reads <c>a:clrScheme</c>. The part lists dark 1, light 1, dark 2, light 2 first; cells count light before dark,
    /// so the first two pairs swap.
    /// </summary>
    public static uint[] Read(XmlReader reader)
    {
        uint[] colors = (uint[])Default.Clone();
        while (reader.Read())
        {
            if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "clrScheme" || reader.IsEmptyElement)
            {
                continue;
            }

            int depth = reader.Depth;
            int index = 0;
            while (OoxmlReading.NextChild(reader, depth) && index < colors.Length)
            {
                uint? color = SchemeColor(reader);
                if (color is uint value)
                {
                    int slot = index switch
                    {
                        0 => 1,
                        1 => 0,
                        2 => 3,
                        3 => 2,
                        _ => index,
                    };
                    colors[slot] = value;
                }

                index++;
            }

            break;
        }

        return colors;
    }

    /// <summary>The colour in one scheme entry (<c>a:dk1</c> and the like), consuming it.</summary>
    private static uint? SchemeColor(XmlReader reader)
    {
        if (reader.IsEmptyElement)
        {
            return null;
        }

        uint? color = null;
        int depth = reader.Depth;
        while (OoxmlReading.NextChild(reader, depth))
        {
            string? hex = reader.LocalName switch
            {
                "srgbClr" => OoxmlReading.Attribute(reader, "val"),
                "sysClr" => OoxmlReading.Attribute(reader, "lastClr"),
                _ => null,
            };
            if (color is null && uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint value))
            {
                color = value & 0xFFFFFF;
            }

            OoxmlReading.Skip(reader);
        }

        return color;
    }
}

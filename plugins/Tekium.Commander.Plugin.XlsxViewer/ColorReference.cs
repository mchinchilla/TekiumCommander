using System.Globalization;
using System.Xml;
using Tekium.Commander.Plugin.Ooxml;

namespace Tekium.Commander.Plugin.XlsxViewer;

/// <summary>
/// A colour as a workbook writes it: as RGB, as one of the theme's twelve, or as one of the 64 indexed ones, lighter or
/// darker by a tint. Kept as written until the whole styles part is read: the indexed colours come last in it.
/// </summary>
internal readonly record struct ColorReference(uint? Rgb, int? Theme, int? Indexed, double Tint)
{
    /// <summary>Reads the attributes of a <c>color</c>, <c>fgColor</c> or the like; null for automatic or none.</summary>
    public static ColorReference? Read(XmlReader reader)
    {
        if (OoxmlReading.OnOffAttribute(reader, "auto"))
        {
            return null;
        }

        double tint = OoxmlReading.Number(reader, "tint") ?? 0;
        if (OoxmlReading.Attribute(reader, "rgb") is { } rgb
            && uint.TryParse(rgb, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint argb))
        {
            // Six digits are RGB; eight, ARGB. Spreadsheets ignore the alpha of a cell colour: always opaque.
            return new ColorReference(0xFF000000 | (argb & 0xFFFFFF), null, null, tint);
        }

        if (OoxmlReading.Integer(reader, "theme") is int theme)
        {
            return new ColorReference(null, theme, null, tint);
        }

        if (OoxmlReading.Integer(reader, "indexed") is int indexed)
        {
            return new ColorReference(null, null, indexed, tint);
        }

        return null;
    }
}

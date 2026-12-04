using System.Globalization;
using System.Xml;
using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.Plugin.Ooxml;

namespace Tekium.Commander.Plugin.XlsxViewer;

/// <summary>
/// The styles part, turned into the contract's <see cref="CellStyle"/> list: number formats written out, colours
/// resolved against the theme. Cells name a style by its index in <c>cellXfs</c>; differential formats (conditional
/// formatting) and named styles are left out.
/// </summary>
internal static class WorkbookStyles
{
    /// <summary>Spreadsheets allow 64,000 cell formats; past this many the rest take the default.</summary>
    internal const int MaxStyles = 65_536;

    /// <summary>The style of a workbook with no styles part.</summary>
    internal static readonly CellStyle Default = new("General");

    public static List<CellStyle> Read(XmlReader reader, uint[] theme, CultureInfo culture)
    {
        var numberFormats = new Dictionary<int, string>();
        var fonts = new List<SheetFont>();
        var fills = new List<ColorReference?>();
        var borders = new List<CellBorders>();
        var records = new List<CellFormatRecord>();
        uint[] indexed = SheetPalette.DefaultIndexed;
        while (reader.Read())
        {
            if (reader.NodeType != XmlNodeType.Element || reader.Depth != 1 || reader.IsEmptyElement)
            {
                continue;
            }

            switch (reader.LocalName)
            {
                case "numFmts":
                    Each(reader, "numFmt", () =>
                    {
                        if (OoxmlReading.Integer(reader, "numFmtId") is int id && OoxmlReading.Attribute(reader, "formatCode") is { } code)
                        {
                            numberFormats[id] = code;
                        }

                        OoxmlReading.Skip(reader);
                    });
                    break;
                case "fonts":
                    Each(reader, "font", () => fonts.Add(Font(reader)));
                    break;
                case "fills":
                    Each(reader, "fill", () => fills.Add(Fill(reader)));
                    break;
                case "borders":
                    Each(reader, "border", () => borders.Add(Border(reader)));
                    break;
                case "cellXfs":
                    Each(reader, "xf", () =>
                    {
                        if (records.Count < MaxStyles)
                        {
                            records.Add(Record(reader));
                        }
                        else
                        {
                            OoxmlReading.Skip(reader);
                        }
                    });
                    break;
                case "colors":
                    indexed = IndexedColors(reader) ?? indexed;
                    break;
                default:
                    OoxmlReading.Skip(reader);
                    break;
            }
        }

        var palette = new SheetPalette(theme, indexed);
        var styles = new List<CellStyle>(Math.Max(records.Count, 1));
        foreach (CellFormatRecord record in records)
        {
            SheetFont font = record.Font >= 0 && record.Font < fonts.Count ? fonts[record.Font] : default;
            styles.Add(new CellStyle(numberFormats.TryGetValue(record.NumberFormat, out string? code) ? code : BuiltInFormats.Code(record.NumberFormat, culture))
            {
                Font = font.Style,
                FontSize = font.Size,
                Color = palette.Resolve(font.Color),
                Fill = record.Fill >= 0 && record.Fill < fills.Count ? palette.Resolve(fills[record.Fill]) : null,
                Horizontal = record.Horizontal,
                Vertical = record.Vertical,
                Wrap = record.Wrap,
                Indent = record.Indent,
                Borders = record.Border >= 0 && record.Border < borders.Count ? borders[record.Border] : CellBorders.None,
            });
        }

        if (styles.Count == 0)
        {
            styles.Add(Default);
        }

        return styles;
    }

    /// <summary>Calls <paramref name="read"/> on each child named <paramref name="name"/>; it consumes the child.</summary>
    private static void Each(XmlReader reader, string name, Action read)
    {
        int depth = reader.Depth;
        while (OoxmlReading.NextChild(reader, depth))
        {
            if (reader.LocalName == name)
            {
                read();
            }
            else
            {
                OoxmlReading.Skip(reader);
            }
        }
    }

    private static SheetFont Font(XmlReader reader)
    {
        RunStyle style = RunStyle.None;
        double size = 0;
        ColorReference? color = null;
        if (reader.IsEmptyElement)
        {
            return default;
        }

        int depth = reader.Depth;
        while (OoxmlReading.NextChild(reader, depth))
        {
            switch (reader.LocalName)
            {
                case "b" when OoxmlReading.OnOff(reader):
                    style |= RunStyle.Bold;
                    break;
                case "i" when OoxmlReading.OnOff(reader):
                    style |= RunStyle.Italic;
                    break;
                case "u" when OoxmlReading.Attribute(reader, "val") is not "none":
                    style |= RunStyle.Underline;
                    break;
                case "strike" when OoxmlReading.OnOff(reader):
                    style |= RunStyle.Strikethrough;
                    break;
                case "vertAlign":
                    style |= OoxmlReading.Attribute(reader, "val") switch
                    {
                        "superscript" => RunStyle.Superscript,
                        "subscript" => RunStyle.Subscript,
                        _ => RunStyle.None,
                    };
                    break;
                case "sz":
                    size = OoxmlReading.Number(reader, "val") ?? 0;
                    break;
                case "color":
                    color = ColorReference.Read(reader);
                    break;
                case "name" when Monospace(OoxmlReading.Attribute(reader, "val")):
                    style |= RunStyle.Monospace;
                    break;
            }

            OoxmlReading.Skip(reader);
        }

        return new SheetFont(style, size, color);
    }

    /// <summary>A fixed-width face by its name; "Mono" only as a word of its own ("Monotype Corsiva" is not).</summary>
    private static bool Monospace(string? font) =>
        font is not null
        && (font.Contains("Courier", StringComparison.OrdinalIgnoreCase)
            || font.Contains("Consolas", StringComparison.OrdinalIgnoreCase)
            || font.Contains("Menlo", StringComparison.OrdinalIgnoreCase)
            || font.Equals("Monaco", StringComparison.OrdinalIgnoreCase)
            || font.Contains(" Mono", StringComparison.OrdinalIgnoreCase)
            || font.Contains("Lucida Console", StringComparison.OrdinalIgnoreCase)
            || font.Contains("Cascadia", StringComparison.OrdinalIgnoreCase));

    /// <summary>A fill's colour: the foreground of any pattern but none (gray125 is a pattern too), or a gradient's first stop.</summary>
    private static ColorReference? Fill(XmlReader reader)
    {
        if (reader.IsEmptyElement)
        {
            return null;
        }

        ColorReference? color = null;
        int depth = reader.Depth;
        while (OoxmlReading.NextChild(reader, depth))
        {
            if (reader.LocalName == "patternFill")
            {
                string? pattern = OoxmlReading.Attribute(reader, "patternType");
                if (pattern is null or "none" || reader.IsEmptyElement)
                {
                    OoxmlReading.Skip(reader);
                    continue;
                }

                int patternDepth = reader.Depth;
                while (OoxmlReading.NextChild(reader, patternDepth))
                {
                    if (reader.LocalName == "fgColor")
                    {
                        color = ColorReference.Read(reader);
                    }

                    OoxmlReading.Skip(reader);
                }
            }
            else if (reader.LocalName == "gradientFill" && !reader.IsEmptyElement)
            {
                int gradientDepth = reader.Depth;
                while (reader.Read() && reader.Depth > gradientDepth)
                {
                    if (color is null && reader.NodeType == XmlNodeType.Element && reader.LocalName == "color")
                    {
                        color = ColorReference.Read(reader);
                    }
                }
            }
            else
            {
                OoxmlReading.Skip(reader);
            }
        }

        return color;
    }

    private static CellBorders Border(XmlReader reader)
    {
        CellBorders borders = CellBorders.None;
        if (reader.IsEmptyElement)
        {
            return borders;
        }

        int depth = reader.Depth;
        while (OoxmlReading.NextChild(reader, depth))
        {
            if (OoxmlReading.Attribute(reader, "style") is not (null or "none"))
            {
                borders |= reader.LocalName switch
                {
                    "left" or "start" => CellBorders.Start,
                    "right" or "end" => CellBorders.End,
                    "top" => CellBorders.Top,
                    "bottom" => CellBorders.Bottom,
                    _ => CellBorders.None,
                };
            }

            OoxmlReading.Skip(reader);
        }

        return borders;
    }

    private static CellFormatRecord Record(XmlReader reader)
    {
        var record = new CellFormatRecord(
            OoxmlReading.Integer(reader, "numFmtId") ?? 0,
            OoxmlReading.Integer(reader, "fontId") ?? 0,
            OoxmlReading.Integer(reader, "fillId") ?? 0,
            OoxmlReading.Integer(reader, "borderId") ?? 0,
            CellAlignment.General,
            CellVerticalAlignment.Bottom,
            false,
            0);
        if (reader.IsEmptyElement)
        {
            return record;
        }

        int depth = reader.Depth;
        while (OoxmlReading.NextChild(reader, depth))
        {
            if (reader.LocalName == "alignment")
            {
                record = record with
                {
                    Horizontal = OoxmlReading.Attribute(reader, "horizontal") switch
                    {
                        "left" or "justify" or "fill" or "distributed" => CellAlignment.Start,
                        "center" or "centerContinuous" => CellAlignment.Center,
                        "right" => CellAlignment.End,
                        _ => CellAlignment.General,
                    },
                    Vertical = OoxmlReading.Attribute(reader, "vertical") switch
                    {
                        "top" => CellVerticalAlignment.Top,
                        "center" or "justify" or "distributed" => CellVerticalAlignment.Center,
                        _ => CellVerticalAlignment.Bottom,
                    },
                    Wrap = OoxmlReading.OnOffAttribute(reader, "wrapText"),
                    Indent = Math.Clamp(OoxmlReading.Integer(reader, "indent") ?? 0, 0, 250),
                };
            }

            OoxmlReading.Skip(reader);
        }

        return record;
    }

    /// <summary>The workbook's own 64 indexed colours, when it replaces the default ones.</summary>
    private static uint[]? IndexedColors(XmlReader reader)
    {
        uint[]? colors = null;
        int depth = reader.Depth;
        while (OoxmlReading.NextChild(reader, depth))
        {
            if (reader.LocalName != "indexedColors" || reader.IsEmptyElement)
            {
                OoxmlReading.Skip(reader);
                continue;
            }

            colors = (uint[])SheetPalette.DefaultIndexed.Clone();
            int index = 0;
            int listDepth = reader.Depth;
            while (OoxmlReading.NextChild(reader, listDepth))
            {
                if (index < colors.Length && OoxmlReading.Attribute(reader, "rgb") is { } rgb
                    && uint.TryParse(rgb, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint value))
                {
                    colors[index] = value & 0xFFFFFF;
                }

                index++;
                OoxmlReading.Skip(reader);
            }
        }

        return colors;
    }
}

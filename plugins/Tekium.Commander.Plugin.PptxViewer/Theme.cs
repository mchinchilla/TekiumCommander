using System.Globalization;
using System.Xml.Linq;

namespace Tekium.Commander.Plugin.PptxViewer;

/// <summary>
/// A theme: its twelve named colours, its two fonts, and its lists of fills, lines and backgrounds that shapes refer
/// to by number (<c>fillRef idx="2"</c>).
/// </summary>
internal sealed class Theme
{
    private static readonly XNamespace A = DrawingNames.A;

    /// <summary>The Office theme's colours, for a presentation without one.</summary>
    internal static readonly Theme Default = new(
        new Dictionary<string, uint>(StringComparer.Ordinal)
        {
            ["dk1"] = 0xFF000000, ["lt1"] = 0xFFFFFFFF, ["dk2"] = 0xFF44546A, ["lt2"] = 0xFFE7E6E6,
            ["accent1"] = 0xFF4472C4, ["accent2"] = 0xFFED7D31, ["accent3"] = 0xFFA5A5A5, ["accent4"] = 0xFFFFC000,
            ["accent5"] = 0xFF5B9BD5, ["accent6"] = 0xFF70AD47, ["hlink"] = 0xFF0563C1, ["folHlink"] = 0xFF954F72,
        },
        "Calibri Light",
        "Calibri",
        [],
        [],
        [],
        string.Empty);

    private Theme(Dictionary<string, uint> colors, string majorFont, string minorFont, List<XElement> fills, List<XElement> lines, List<XElement> backgrounds, string part)
    {
        Part = part;
        Colors = colors;
        MajorFont = majorFont;
        MinorFont = minorFont;
        Fills = fills;
        Lines = lines;
        Backgrounds = backgrounds;
    }

    /// <summary>The theme's part: its pictures (a background texture) are its relationships.</summary>
    public string Part { get; }

    /// <summary>dk1, lt1, dk2, lt2, accent1 to accent6, hlink, folHlink: as 0xAARRGGBB.</summary>
    public Dictionary<string, uint> Colors { get; }

    /// <summary>The headings' face (<c>+mj-lt</c>).</summary>
    public string MajorFont { get; }

    /// <summary>The body's face (<c>+mn-lt</c>).</summary>
    public string MinorFont { get; }

    /// <summary>fillStyleLst: <c>idx</c> 1 to 3.</summary>
    public List<XElement> Fills { get; }

    /// <summary>lnStyleLst: <c>idx</c> 1 to 3.</summary>
    public List<XElement> Lines { get; }

    /// <summary>bgFillStyleLst: <c>idx</c> 1001 to 1003.</summary>
    public List<XElement> Backgrounds { get; }

    public static Theme Read(XElement? root, string part)
    {
        XElement? elements = root?.Element(A + "themeElements");
        if (elements is null)
        {
            return Default;
        }

        var colors = new Dictionary<string, uint>(Default.Colors, StringComparer.Ordinal);
        if (elements.Element(A + "clrScheme") is { } scheme)
        {
            foreach (XElement entry in scheme.Elements())
            {
                if (entry.Elements().FirstOrDefault() is { } color && Literal(color) is uint value)
                {
                    colors[entry.Name.LocalName] = value;
                }
            }
        }

        XElement? fonts = elements.Element(A + "fontScheme");
        string major = fonts?.Element(A + "majorFont")?.Element(A + "latin")?.Attribute("typeface")?.Value ?? Default.MajorFont;
        string minor = fonts?.Element(A + "minorFont")?.Element(A + "latin")?.Attribute("typeface")?.Value ?? Default.MinorFont;
        XElement? formats = elements.Element(A + "fmtScheme");
        return new Theme(
            colors,
            major,
            minor,
            Children(formats?.Element(A + "fillStyleLst")),
            Children(formats?.Element(A + "lnStyleLst")),
            Children(formats?.Element(A + "bgFillStyleLst")),
            part);
    }

    /// <summary>A colour given outright (<c>srgbClr</c>, <c>sysClr</c>), with its changes; null for one that refers to others.</summary>
    internal static uint? Literal(XElement color)
    {
        uint? value = color.Name.LocalName switch
        {
            "srgbClr" => Hex(color.Attribute("val")?.Value),
            "sysClr" => Hex(color.Attribute("lastClr")?.Value) ?? (color.Attribute("val")?.Value is "window" ? 0xFFFFFFFF : 0xFF000000),
            "scrgbClr" => Scrgb(color),
            "hslClr" => HslColor(color),
            "prstClr" => Preset(color.Attribute("val")?.Value),
            _ => null,
        };
        return value is uint found ? ColorTransform.Apply(found, color) : null;
    }

    internal static uint? Hex(string? text) =>
        text is { Length: 6 } && uint.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgb)
            ? ColorTransform.Opaque(rgb)
            : null;

    private static List<XElement> Children(XElement? list) => list is null ? [] : [.. list.Elements()];

    private static uint Scrgb(XElement color)
    {
        static uint Channel(XElement color, string name)
        {
            double linear = Math.Clamp(Emu.Fraction(color, name) ?? 0, 0, 1);
            double c = linear <= 0.0031308 ? linear * 12.92 : (1.055 * Math.Pow(linear, 1 / 2.4)) - 0.055;
            return (uint)Math.Round(c * 255);
        }

        return 0xFF000000 | (Channel(color, "r") << 16) | (Channel(color, "g") << 8) | Channel(color, "b");
    }

    private static uint HslColor(XElement color)
    {
        double h = (Emu.Long(color, "hue") ?? 0) / 60000.0 / 360;
        (double r, double g, double b) = ColorTransform.FromHsl(h, Emu.Fraction(color, "sat") ?? 0, Emu.Fraction(color, "lum") ?? 0);
        return 0xFF000000 | ((uint)Math.Round(r * 255) << 16) | ((uint)Math.Round(g * 255) << 8) | (uint)Math.Round(b * 255);
    }

    /// <summary>The preset colours a file is likely to name; the rest of the 140 are black.</summary>
    private static uint Preset(string? name) => name switch
    {
        "white" => 0xFFFFFFFF,
        "red" => 0xFFFF0000,
        "green" => 0xFF008000,
        "lime" => 0xFF00FF00,
        "blue" => 0xFF0000FF,
        "yellow" => 0xFFFFFF00,
        "cyan" or "aqua" => 0xFF00FFFF,
        "magenta" or "fuchsia" => 0xFFFF00FF,
        "gray" or "grey" => 0xFF808080,
        "silver" => 0xFFC0C0C0,
        "orange" => 0xFFFFA500,
        "purple" => 0xFF800080,
        "navy" => 0xFF000080,
        "maroon" => 0xFF800000,
        "olive" => 0xFF808000,
        "teal" => 0xFF008080,
        "ltGray" or "lightGray" => 0xFFD3D3D3,
        "dkGray" or "darkGray" => 0xFFA9A9A9,
        _ => 0xFF000000,
    };
}

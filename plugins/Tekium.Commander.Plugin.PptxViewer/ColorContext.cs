using System.Xml.Linq;

namespace Tekium.Commander.Plugin.PptxViewer;

/// <summary>
/// Resolves a colour on a slide: a scheme name goes through the master's colour map (bg1 is lt1, tx1 is dk1, unless a
/// layout or slide overrides it) to the theme, then takes its changes.
/// </summary>
internal sealed class ColorContext(Theme theme, Dictionary<string, string> map)
{
    private static readonly string[] MapNames = ["bg1", "tx1", "bg2", "tx2", "accent1", "accent2", "accent3", "accent4", "accent5", "accent6", "hlink", "folHlink"];

    public Theme Theme { get; } = theme;

    /// <summary>The master's map, from <c>p:clrMap</c>.</summary>
    public static Dictionary<string, string> ReadMap(XElement? map)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["bg1"] = "lt1", ["tx1"] = "dk1", ["bg2"] = "lt2", ["tx2"] = "dk2",
        };
        if (map is null)
        {
            return result;
        }

        foreach (string name in MapNames)
        {
            if (map.Attribute(name)?.Value is { } target)
            {
                result[name] = target;
            }
        }

        return result;
    }

    /// <summary>The same theme with a layout's or slide's map in place of this one, if it has one.</summary>
    public ColorContext Override(XElement? colorMapOverride)
    {
        XElement? replacement = colorMapOverride?.Element(DrawingNames.A + "overrideClrMapping");
        return replacement is null ? this : new ColorContext(Theme, ReadMap(replacement));
    }

    /// <summary>
    /// The colour in an element that holds one (<c>solidFill</c>, <c>fgClr</c>, <c>gs</c>); null when it holds none.
    /// <paramref name="placeholder"/> stands for <c>phClr</c>, the colour a theme style is used with.
    /// </summary>
    public uint? ColorIn(XElement? holder, uint? placeholder = null)
    {
        if (holder is null)
        {
            return null;
        }

        foreach (XElement color in holder.Elements())
        {
            if (Resolve(color, placeholder) is uint value)
            {
                return value;
            }
        }

        return null;
    }

    /// <summary>One colour element (<c>srgbClr</c>, <c>schemeClr</c> and the rest).</summary>
    public uint? Resolve(XElement color, uint? placeholder = null)
    {
        if (color.Name.Namespace != DrawingNames.A)
        {
            return null;
        }

        if (color.Name.LocalName != "schemeClr")
        {
            return Theme.Literal(color);
        }

        string name = color.Attribute("val")?.Value ?? "tx1";
        uint? value = name == "phClr" ? placeholder ?? 0xFF000000 : Scheme(name);
        return value is uint found ? ColorTransform.Apply(found, color) : null;
    }

    /// <summary>A scheme name (<c>tx1</c>, <c>accent2</c>, <c>dk1</c>) as a colour.</summary>
    public uint? Scheme(string name)
    {
        string themeName = map.TryGetValue(name, out string? mapped) ? mapped : name;
        return Theme.Colors.TryGetValue(themeName, out uint value) ? value : null;
    }
}

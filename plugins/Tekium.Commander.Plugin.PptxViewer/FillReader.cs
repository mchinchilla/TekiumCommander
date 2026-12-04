using System.Xml.Linq;
using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.Plugin.Ooxml;

namespace Tekium.Commander.Plugin.PptxViewer;

/// <summary>Reads DrawingML fills and lines, resolving their colours and pictures.</summary>
internal sealed class FillReader(PartLoader parts, PictureStore pictures)
{
    private static readonly XNamespace A = DrawingNames.A;

    /// <summary>
    /// The fill among an element's children (<c>spPr</c>, <c>bgPr</c>, <c>tcPr</c>). <paramref name="part"/> is the
    /// part the element is in, for its pictures; <paramref name="groupFill"/> what <c>grpFill</c> stands for.
    /// </summary>
    public FillChoice Read(XElement? holder, ColorContext colors, string part, uint? placeholder = null, SlideFill? groupFill = null)
    {
        if (holder is null)
        {
            return FillChoice.Unspecified;
        }

        foreach (XElement child in holder.Elements())
        {
            if (child.Name.Namespace != A)
            {
                continue;
            }

            switch (child.Name.LocalName)
            {
                case "noFill":
                    return FillChoice.NoFill;
                case "solidFill" or "gradFill" or "blipFill" or "pattFill":
                    return new FillChoice(true, Fill(child, colors, part, placeholder));
                case "grpFill":
                    return new FillChoice(true, groupFill);
                default:
                    break;
            }
        }

        return FillChoice.Unspecified;
    }

    /// <summary>One fill element; null for none, or one that cannot be read.</summary>
    public SlideFill? Fill(XElement fill, ColorContext colors, string part, uint? placeholder = null)
    {
        switch (fill.Name.LocalName)
        {
            case "solidFill":
                return colors.ColorIn(fill, placeholder) is uint color ? new SolidFill(color) : null;
            case "pattFill":
                // A pattern is drawn as its foreground: a hatched area reads as the colour it is hatched in.
                return colors.ColorIn(fill.Element(A + "fgClr"), placeholder) is uint foreground ? new SolidFill(foreground) : null;
            case "gradFill":
                return Gradient(fill, colors, placeholder) is { } gradient ? (SlideFill)gradient : (SlideFill?)null;
            case "blipFill":
                return Picture(fill, part) is { } picture ? (SlideFill)picture : (SlideFill?)null;
            default:
                return null;
        }
    }

    /// <summary>
    /// The line in an <c>a:ln</c>: null when it draws nothing; <paramref name="specified"/> says whether it said
    /// anything about its colour at all.
    /// </summary>
    public static SlideOutline? Line(XElement? line, ColorContext colors, uint? placeholder, out bool specified, SlideOutline? inherited = null)
    {
        specified = false;
        if (line is null)
        {
            return inherited;
        }

        double width = Emu.PointsOf(line, "w") ?? inherited?.Width ?? 0.75;
        uint? color = inherited?.Color;
        bool drawn = inherited is not null;
        foreach (XElement child in line.Elements())
        {
            switch (child.Name.LocalName)
            {
                case "noFill":
                    specified = true;
                    return null;
                case "solidFill":
                    specified = true;
                    color = colors.ColorIn(child, placeholder);
                    drawn = color is not null;
                    break;
                case "gradFill":
                    specified = true;
                    color = Gradient(child, colors, placeholder) is { } gradient && gradient.Stops.Count > 0 ? gradient.Stops[0].Color : null;
                    drawn = color is not null;
                    break;
                case "pattFill":
                    specified = true;
                    color = colors.ColorIn(child.Element(A + "fgClr"), placeholder);
                    drawn = color is not null;
                    break;
                default:
                    break;
            }
        }

        if (!drawn || color is not uint found)
        {
            return null;
        }

        return new SlideOutline(found, width)
        {
            Dashes = Dashes(line.Element(A + "prstDash")?.Attribute("val")?.Value) ?? inherited?.Dashes,
            StartArrow = Arrow(line.Element(A + "headEnd")) ?? inherited?.StartArrow ?? false,
            EndArrow = Arrow(line.Element(A + "tailEnd")) ?? inherited?.EndArrow ?? false,
        };
    }

    private static bool? Arrow(XElement? end) => end?.Attribute("type")?.Value is { } type ? type != "none" : null;

    /// <summary>A preset dash as dashes and gaps in line widths; null for a solid line.</summary>
    private static double[]? Dashes(string? preset) => preset switch
    {
        "dash" => [4, 3],
        "sysDash" => [3, 1],
        "dot" or "sysDot" => [1, 1],
        "lgDash" => [8, 3],
        "dashDot" => [4, 3, 1, 3],
        "sysDashDot" => [3, 1, 1, 1],
        "lgDashDot" => [8, 3, 1, 3],
        "lgDashDotDot" or "sysDashDotDot" => [8, 3, 1, 3, 1, 3],
        _ => null,
    };

    private static GradientFill? Gradient(XElement fill, ColorContext colors, uint? placeholder)
    {
        var stops = new List<GradientStop>();
        foreach (XElement stop in fill.Element(A + "gsLst")?.Elements(A + "gs") ?? [])
        {
            if (colors.ColorIn(stop, placeholder) is uint color)
            {
                stops.Add(new GradientStop(Math.Clamp(Emu.Fraction(stop, "pos") ?? 0, 0, 1), color));
            }
        }

        if (stops.Count == 0)
        {
            return null;
        }

        stops.Sort((x, y) => x.Offset.CompareTo(y.Offset));
        if (stops.Count == 1)
        {
            stops.Add(stops[0] with { Offset = 1 });
        }

        // The focus is the middle of fillToRect, given as insets from each side.
        XElement? path = fill.Element(A + "path");
        XElement? focus = path?.Element(A + "fillToRect");
        double left = Emu.Fraction(focus, "l") ?? 0;
        double top = Emu.Fraction(focus, "t") ?? 0;
        double right = Emu.Fraction(focus, "r") ?? 0;
        double bottom = Emu.Fraction(focus, "b") ?? 0;
        return new GradientFill(stops, Emu.Degrees(fill.Element(A + "lin"), "ang") ?? 90)
        {
            Radial = path is not null,
            Center = focus is null ? (0.5, 0.5) : (Math.Clamp((left + 1 - right) / 2, 0, 1), Math.Clamp((top + 1 - bottom) / 2, 0, 1)),
        };
    }

    private PictureFill? Picture(XElement fill, string part)
    {
        XElement? blip = fill.Element(A + "blip");
        // A picture kept only as SVG (no bitmap beside it) is still a picture: one the app says it does not show.
        string? id = blip?.Attribute(DrawingNames.R + "embed")?.Value
            ?? SvgBlip(blip)?.Attribute(DrawingNames.R + "embed")?.Value;
        if (id is null || !parts.Relationships(part).TryGetValue(id, out PartRelationship target) || target.External)
        {
            return null;
        }

        XElement? source = fill.Element(A + "srcRect");
        return new PictureFill(pictures.Get(target.Target))
        {
            Crop = new SlideInsets(
                Emu.Fraction(source, "l") ?? 0,
                Emu.Fraction(source, "t") ?? 0,
                Emu.Fraction(source, "r") ?? 0,
                Emu.Fraction(source, "b") ?? 0),
            Tiled = fill.Element(A + "tile") is not null,
            Opacity = Math.Clamp(Emu.Fraction(blip!.Element(A + "alphaModFix"), "amt") ?? 1, 0, 1),
        };
    }

    private static XElement? SvgBlip(XElement? blip)
    {
        foreach (XElement element in blip?.Descendants() ?? [])
        {
            if (element.Name.LocalName == "svgBlip")
            {
                return element;
            }
        }

        return null;
    }
}

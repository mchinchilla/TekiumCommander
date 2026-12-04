using System.Xml.Linq;
using Tekium.Commander.Abstractions.Viewing;

namespace Tekium.Commander.Plugin.PptxViewer;

/// <summary>An element's geometry: a preset by name and adjustments, or custom paths over guides (docs/adr/0040 §3).</summary>
internal static class GeometryReader
{
    /// <summary>Paths and points a custom geometry may have, together; past this the rest is left out.</summary>
    internal const int MaxCommands = 100_000;

    private static readonly XNamespace A = DrawingNames.A;

    /// <summary>The geometry in <paramref name="shapeProperties"/> for bounds of this size, in points; null when it has none.</summary>
    public static SlideGeometry? Read(XElement? shapeProperties, double width, double height)
    {
        if (shapeProperties?.Element(A + "custGeom") is { } custom)
        {
            return Custom(custom, width, height);
        }

        if (shapeProperties?.Element(A + "prstGeom") is { } preset)
        {
            var guides = new ShapeGuides(width, height);
            return PresetGeometry.Build(preset.Attribute("prst")?.Value ?? "rect", guides, preset.Element(A + "avLst"));
        }

        return null;
    }

    /// <summary>
    /// Custom paths: worked out in English metric units, as the file writes its guides, each path in its own
    /// coordinates (<c>w</c>, <c>h</c>), then scaled to the bounds in points.
    /// </summary>
    private static SlideGeometry? Custom(XElement custom, double width, double height)
    {
        double widthEmu = width * Emu.PerPoint;
        double heightEmu = height * Emu.PerPoint;
        var guides = new ShapeGuides(widthEmu, heightEmu);
        guides.Define(custom.Element(A + "avLst"));
        guides.Define(custom.Element(A + "gdLst"));
        var paths = new List<SlidePath>();
        int commands = 0;
        foreach (XElement path in custom.Element(A + "pathLst")?.Elements(A + "path") ?? [])
        {
            double pathWidth = Emu.Long(path, "w") ?? 0;
            double pathHeight = Emu.Long(path, "h") ?? 0;
            double scaleX = (pathWidth > 0 ? widthEmu / pathWidth : 1) / Emu.PerPoint;
            double scaleY = (pathHeight > 0 ? heightEmu / pathHeight : 1) / Emu.PerPoint;
            var builder = new PathBuilder();
            foreach (XElement step in path.Elements())
            {
                if (++commands > MaxCommands)
                {
                    break;
                }

                Step(builder, step, guides);
            }

            if (builder.Count == 0)
            {
                continue;
            }

            string fill = path.Attribute("fill")?.Value ?? "norm";
            paths.Add(builder.Build(scaleX, scaleY) with
            {
                Filled = fill != "none",
                Stroked = Emu.Flag(path, "stroke") ?? true,
                Shade = Shade(fill),
            });
        }

        return paths.Count == 0 ? null : new SlideGeometry(paths);
    }

    private static void Step(PathBuilder builder, XElement step, ShapeGuides guides)
    {
        switch (step.Name.LocalName)
        {
            case "moveTo":
                (double mx, double my) = Point(step.Element(A + "pt"), guides);
                builder.MoveTo(mx, my);
                break;
            case "lnTo":
                (double lx, double ly) = Point(step.Element(A + "pt"), guides);
                builder.LineTo(lx, ly);
                break;
            case "cubicBezTo":
                XElement[] cubic = [.. step.Elements(A + "pt")];
                if (cubic.Length == 3)
                {
                    (double x1, double y1) = Point(cubic[0], guides);
                    (double x2, double y2) = Point(cubic[1], guides);
                    (double x3, double y3) = Point(cubic[2], guides);
                    builder.CubicTo(x1, y1, x2, y2, x3, y3);
                }

                break;
            case "quadBezTo":
                XElement[] quadratic = [.. step.Elements(A + "pt")];
                if (quadratic.Length == 2)
                {
                    (double x1, double y1) = Point(quadratic[0], guides);
                    (double x2, double y2) = Point(quadratic[1], guides);
                    builder.QuadraticTo(x1, y1, x2, y2);
                }

                break;
            case "arcTo":
                builder.ArcTo(
                    guides.Value(step.Attribute("wR")?.Value ?? "0"),
                    guides.Value(step.Attribute("hR")?.Value ?? "0"),
                    guides.Value(step.Attribute("stAng")?.Value ?? "0") / 60000,
                    guides.Value(step.Attribute("swAng")?.Value ?? "0") / 60000);
                break;
            case "close":
                builder.Close();
                break;
            default:
                break;
        }
    }

    private static (double X, double Y) Point(XElement? point, ShapeGuides guides) =>
        (guides.Value(point?.Attribute("x")?.Value ?? "0"), guides.Value(point?.Attribute("y")?.Value ?? "0"));

    internal static double Shade(string fill) => fill switch
    {
        "darken" => 0.6,
        "darkenLess" => 0.8,
        "lighten" => 1.4,
        "lightenLess" => 1.2,
        _ => 1,
    };
}

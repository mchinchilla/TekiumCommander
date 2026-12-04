using System.Xml.Linq;
using Tekium.Commander.Abstractions.Viewing;

namespace Tekium.Commander.Plugin.PptxViewer;

/// <summary>
/// The preset shapes worked out by name, in points, with their adjustments (docs/adr/0040 §3): the ones the bundled
/// themes and real files use, and their close kin. Any other is drawn as its bounds' rectangle.
/// </summary>
internal static class PresetGeometry
{
    public static SlideGeometry Build(string name, ShapeGuides guides, XElement? adjustments)
    {
        double w = guides["w"];
        double h = guides["h"];
        double ss = guides["ss"];

        // The file's adjustments over each shape's defaults, in 100 000ths.
        double Adjust(string adjustment, double fallback)
        {
            guides[adjustment] = fallback;
            guides.Define(adjustments);
            return guides[adjustment] / 100000;
        }

        switch (name)
        {
            case "roundRect" or "flowChartAlternateProcess" or "wedgeRoundRectCallout":
                return One(Rounded(w, h, ss * Math.Clamp(Adjust("adj", 16667), 0, 0.5), [true, true, true, true]));
            case "round1Rect":
                return One(Rounded(w, h, ss * Math.Clamp(Adjust("adj", 16667), 0, 0.5), [false, true, false, false]));
            case "round2SameRect":
            {
                double top = ss * Math.Clamp(Adjust("adj1", 16667), 0, 0.5);
                double bottom = ss * Math.Clamp(Adjust("adj2", 0), 0, 0.5);
                return One(Corners(w, h, top, top, bottom, bottom));
            }

            case "round2DiagRect":
            {
                double first = ss * Math.Clamp(Adjust("adj1", 16667), 0, 0.5);
                double second = ss * Math.Clamp(Adjust("adj2", 0), 0, 0.5);
                return One(Corners(w, h, first, second, first, second));
            }

            case "flowChartTerminator":
                return One(Rounded(w, h, Math.Min(w, h) / 2, [true, true, true, true]));
            case "ellipse" or "flowChartConnector" or "wedgeEllipseCallout" or "cloud" or "cloudCallout":
                return One(Ellipse(0, 0, w, h));
            case "line" or "straightConnector1":
                return Open(new PathBuilder().MoveTo(0, 0).LineTo(w, h));
            case "bentConnector2":
                return Open(new PathBuilder().MoveTo(0, 0).LineTo(w, 0).LineTo(w, h));
            case "bentConnector3" or "bentConnector4" or "bentConnector5":
            {
                double x = w * Adjust("adj1", 50000);
                return Open(new PathBuilder().MoveTo(0, 0).LineTo(x, 0).LineTo(x, h).LineTo(w, h));
            }

            case "curvedConnector2" or "curvedConnector3" or "curvedConnector4" or "curvedConnector5":
            {
                double x = w * Adjust("adj1", 50000);
                return Open(new PathBuilder().MoveTo(0, 0).CubicTo(x, 0, x, h, w, h));
            }

            case "triangle" or "flowChartExtract":
                return Polygon((w * Adjust("adj", 50000), 0), (w, h), (0, h));
            case "flowChartMerge":
                return Polygon((0, 0), (w, 0), (w / 2, h));
            case "rtTriangle":
                return Polygon((0, 0), (w, h), (0, h));
            case "diamond" or "flowChartDecision":
                return Polygon((w / 2, 0), (w, h / 2), (w / 2, h), (0, h / 2));
            case "parallelogram" or "flowChartInputOutput":
            {
                double x = name == "parallelogram" ? Math.Min(w, ss * Adjust("adj", 25000)) : w / 5;
                return Polygon((x, 0), (w, 0), (w - x, h), (0, h));
            }

            case "trapezoid":
            {
                double x = Math.Min(w / 2, ss * Adjust("adj", 25000));
                return Polygon((x, 0), (w - x, 0), (w, h), (0, h));
            }

            case "pentagon":
                return Polygon((w / 2, 0), (w, h * 0.382), (w * 0.809, h), (w * 0.191, h), (0, h * 0.382));
            case "hexagon":
            {
                double x = Math.Min(w / 2, ss * Adjust("adj", 25000));
                return Polygon((0, h / 2), (x, 0), (w - x, 0), (w, h / 2), (w - x, h), (x, h));
            }

            case "octagon":
            {
                double x = Math.Min(Math.Min(w, h) / 2, ss * Adjust("adj", 29289));
                return Polygon((x, 0), (w - x, 0), (w, x), (w, h - x), (w - x, h), (x, h), (0, h - x), (0, x));
            }

            case "homePlate" or "flowChartOffpageConnector":
            {
                double x = w - Math.Min(w, ss * Adjust("adj", 50000));
                return Polygon((0, 0), (x, 0), (w, h / 2), (x, h), (0, h));
            }

            case "chevron":
            {
                double x = Math.Min(w, ss * Adjust("adj", 50000));
                return Polygon((0, 0), (w - x, 0), (w, h / 2), (w - x, h), (0, h), (x, h / 2));
            }

            case "rightArrow" or "leftArrow" or "upArrow" or "downArrow":
                return Arrow(name, w, h, ss, Adjust("adj1", 50000), Adjust("adj2", 50000));
            case "plus" or "flowChartSummingJunction":
            {
                double x = Math.Min(ss / 2, ss * Adjust("adj", 25000));
                return Polygon((x, 0), (w - x, 0), (w - x, x), (w, x), (w, h - x), (w - x, h - x), (w - x, h), (x, h), (x, h - x), (0, h - x), (0, x), (x, x));
            }

            case "star5":
                return Star(w, h, 5, Adjust("adj", 19098) * 2);
            case "star4":
                return Star(w, h, 4, Adjust("adj", 12500) * 2);
            case "star6":
                return Star(w, h, 6, Adjust("adj", 28868) * 2);
            case "snip1Rect":
            {
                double x = ss * Math.Clamp(Adjust("adj", 16667), 0, 0.5);
                return Polygon((0, 0), (w - x, 0), (w, x), (w, h), (0, h));
            }

            case "snip2SameRect":
            {
                double x = ss * Math.Clamp(Adjust("adj1", 16667), 0, 0.5);
                return Polygon((x, 0), (w - x, 0), (w, x), (w, h), (0, h), (0, x));
            }

            case "donut":
            {
                double t = Math.Min(ss / 2, ss * Adjust("adj", 25000));
                PathBuilder ring = Ellipse(0, 0, w, h);
                AddEllipse(ring, t, t, w - (2 * t), h - (2 * t));
                return One(ring);
            }

            case "frame":
            {
                double t = Math.Min(ss / 2, ss * Adjust("adj1", 12500));
                PathBuilder frame = new PathBuilder().MoveTo(0, 0).LineTo(w, 0).LineTo(w, h).LineTo(0, h).Close();
                frame.MoveTo(t, t).LineTo(w - t, t).LineTo(w - t, h - t).LineTo(t, h - t).Close();
                return One(frame);
            }

            case "arc":
            {
                double start = Adjust("adj1", 16200000) * 100000 / 60000;
                double end = Adjust("adj2", 0) * 100000 / 60000;
                double sweep = end - start;
                if (sweep <= 0)
                {
                    sweep += 360;
                }

                double radians = start * Math.PI / 180;
                double t = Math.Atan2(w / 2 * Math.Sin(radians), h / 2 * Math.Cos(radians));
                var arc = new PathBuilder().MoveTo((w / 2) + (w / 2 * Math.Cos(t)), (h / 2) + (h / 2 * Math.Sin(t)));
                arc.ArcTo(w / 2, h / 2, start, sweep);
                return Open(arc);
            }

            default:
                return One(new PathBuilder().MoveTo(0, 0).LineTo(w, 0).LineTo(w, h).LineTo(0, h).Close());
        }
    }

    // An array, never a collection expression typed as the list: for one element the compiler makes a list type of
    // its own in this assembly, and the app holding one keeps the plugin from unloading (docs/adr/0040 §2).
    private static SlideGeometry One(PathBuilder path) => new(new SlidePath[] { path.Build() });

    /// <summary>A line or curve: outlined, never filled.</summary>
    private static SlideGeometry Open(PathBuilder path) => new(new SlidePath[] { path.Build() with { Filled = false } });

    private static SlideGeometry Polygon(params ReadOnlySpan<(double X, double Y)> points)
    {
        var path = new PathBuilder().MoveTo(points[0].X, points[0].Y);
        for (int i = 1; i < points.Length; i++)
        {
            path.LineTo(points[i].X, points[i].Y);
        }

        return One(path.Close());
    }

    private static PathBuilder Ellipse(double x, double y, double w, double h)
    {
        var path = new PathBuilder();
        AddEllipse(path, x, y, w, h);
        return path;
    }

    private static void AddEllipse(PathBuilder path, double x, double y, double w, double h)
    {
        path.MoveTo(x + w, y + (h / 2)).ArcTo(w / 2, h / 2, 0, 360).Close();
    }

    /// <summary>A rectangle with the corners marked rounded, top left first, clockwise.</summary>
    private static PathBuilder Rounded(double w, double h, double r, bool[] corners) =>
        Corners(w, h, corners[0] ? r : 0, corners[1] ? r : 0, corners[2] ? r : 0, corners[3] ? r : 0);

    private static PathBuilder Corners(double w, double h, double topLeft, double topRight, double bottomRight, double bottomLeft)
    {
        var path = new PathBuilder().MoveTo(topLeft, 0).LineTo(w - topRight, 0);
        path.ArcTo(topRight, topRight, 270, 90).LineTo(w, h - bottomRight);
        path.ArcTo(bottomRight, bottomRight, 0, 90).LineTo(bottomLeft, h);
        path.ArcTo(bottomLeft, bottomLeft, 90, 90).LineTo(0, topLeft);
        path.ArcTo(topLeft, topLeft, 180, 90);
        return path.Close();
    }

    /// <summary>
    /// A block arrow: <paramref name="shaft"/> is the shaft's thickness as a fraction of the across size, the head's
    /// length a fraction of the shorter side.
    /// </summary>
    private static SlideGeometry Arrow(string name, double w, double h, double ss, double shaft, double head)
    {
        bool across = name is "rightArrow" or "leftArrow";
        double length = across ? w : h;
        double thickness = across ? h : w;
        double y1 = (thickness / 2) - (thickness * Math.Clamp(shaft, 0, 1) / 2);
        double y2 = thickness - y1;
        double x1 = length - Math.Min(length, ss * head);
        (double Along, double Across)[] points = [(0, y1), (x1, y1), (x1, 0), (length, thickness / 2), (x1, thickness), (x1, y2), (0, y2)];
        var path = new PathBuilder();
        for (int i = 0; i < points.Length; i++)
        {
            (double along, double side) = points[i];
            (double x, double y) = name switch
            {
                "rightArrow" => (along, side),
                "leftArrow" => (w - along, side),
                "downArrow" => (side, along),
                _ => (side, h - along),
            };
            if (i == 0)
            {
                path.MoveTo(x, y);
            }
            else
            {
                path.LineTo(x, y);
            }
        }

        return One(path.Close());
    }

    /// <summary>A star of <paramref name="points"/> tips in the bounds' ellipse, its inner points at <paramref name="inner"/> of the way out.</summary>
    private static SlideGeometry Star(double w, double h, int points, double inner)
    {
        var path = new PathBuilder();
        for (int i = 0; i < points * 2; i++)
        {
            double angle = (-Math.PI / 2) + (i * Math.PI / points);
            double radius = i % 2 == 0 ? 1 : Math.Clamp(inner, 0.05, 1);
            double x = (w / 2) + (w / 2 * radius * Math.Cos(angle));
            double y = (h / 2) + (h / 2 * radius * Math.Sin(angle));
            if (i == 0)
            {
                path.MoveTo(x, y);
            }
            else
            {
                path.LineTo(x, y);
            }
        }

        return One(path.Close());
    }
}

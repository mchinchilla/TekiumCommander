using Tekium.Commander.Abstractions.Viewing;

namespace Tekium.Commander.Plugin.PptxViewer;

/// <summary>Builds one path, in the units it is given: DrawingML arcs become cubic curves, a quarter turn at most each.</summary>
internal sealed class PathBuilder
{
    private readonly List<PathCommand> _commands = [];
    private double _x;
    private double _y;

    public int Count => _commands.Count;

    public PathBuilder MoveTo(double x, double y)
    {
        _commands.Add(new PathCommand(PathVerb.MoveTo, x, y));
        (_x, _y) = (x, y);
        return this;
    }

    public PathBuilder LineTo(double x, double y)
    {
        _commands.Add(new PathCommand(PathVerb.LineTo, x, y));
        (_x, _y) = (x, y);
        return this;
    }

    public PathBuilder CubicTo(double x1, double y1, double x2, double y2, double x3, double y3)
    {
        _commands.Add(new PathCommand(PathVerb.CubicTo, x1, y1, x2, y2, x3, y3));
        (_x, _y) = (x3, y3);
        return this;
    }

    public PathBuilder QuadraticTo(double x1, double y1, double x2, double y2)
    {
        _commands.Add(new PathCommand(PathVerb.QuadraticTo, x1, y1, x2, y2));
        (_x, _y) = (x2, y2);
        return this;
    }

    public PathBuilder Close()
    {
        _commands.Add(new PathCommand(PathVerb.Close, 0, 0));
        return this;
    }

    /// <summary>
    /// An arc of the ellipse with radii <paramref name="radiusX"/> and <paramref name="radiusY"/> that passes through the
    /// current point at <paramref name="startDegrees"/>, turning <paramref name="sweepDegrees"/> (clockwise when positive).
    /// The angles are as seen, not the ellipse's parameter: DrawingML measures them so.
    /// </summary>
    public PathBuilder ArcTo(double radiusX, double radiusY, double startDegrees, double sweepDegrees)
    {
        if (!(radiusX > 0 && radiusY > 0 && double.IsFinite(radiusX) && double.IsFinite(radiusY) && double.IsFinite(startDegrees))
            || !double.IsFinite(sweepDegrees) || sweepDegrees == 0)
        {
            return this;
        }

        // More than a whole turn draws nothing more, and a file can ask for any number of them.
        sweepDegrees = Math.Clamp(sweepDegrees, -360, 360);

        double start = Parameter(radiusX, radiusY, startDegrees);
        double end = Parameter(radiusX, radiusY, startDegrees + sweepDegrees);

        // The parameter's sweep, the same way round as the seen one; a whole turn stays one.
        double sweep;
        if (Math.Abs(sweepDegrees) == 360)
        {
            sweep = Math.Sign(sweepDegrees) * 2 * Math.PI;
        }
        else
        {
            sweep = (end - start) % (2 * Math.PI);
            if (sweepDegrees > 0 && sweep <= 0)
            {
                sweep += 2 * Math.PI;
            }
            else if (sweepDegrees < 0 && sweep >= 0)
            {
                sweep -= 2 * Math.PI;
            }
        }

        double centerX = _x - (radiusX * Math.Cos(start));
        double centerY = _y - (radiusY * Math.Sin(start));
        int segments = Math.Max(1, (int)Math.Ceiling(Math.Abs(sweep) / (Math.PI / 2)));
        double step = sweep / segments;
        double k = 4.0 / 3 * Math.Tan(step / 4);
        double angle = start;
        for (int i = 0; i < segments; i++)
        {
            double next = angle + step;
            double cos0 = Math.Cos(angle), sin0 = Math.Sin(angle);
            double cos1 = Math.Cos(next), sin1 = Math.Sin(next);
            CubicTo(
                centerX + (radiusX * (cos0 - (k * sin0))), centerY + (radiusY * (sin0 + (k * cos0))),
                centerX + (radiusX * (cos1 + (k * sin1))), centerY + (radiusY * (sin1 - (k * cos1))),
                centerX + (radiusX * cos1), centerY + (radiusY * sin1));
            angle = next;
        }

        return this;
    }

    public SlidePath Build() => new(_commands.ToArray());

    /// <summary>The path with every point scaled: a custom geometry is drawn in its own units, then fitted to the shape.</summary>
    public SlidePath Build(double scaleX, double scaleY)
    {
        var commands = new PathCommand[_commands.Count];
        for (int i = 0; i < commands.Length; i++)
        {
            PathCommand c = _commands[i];
            commands[i] = new PathCommand(c.Verb, c.X1 * scaleX, c.Y1 * scaleY, c.X2 * scaleX, c.Y2 * scaleY, c.X3 * scaleX, c.Y3 * scaleY);
        }

        return new SlidePath(commands);
    }

    /// <summary>The ellipse's parameter for a seen angle.</summary>
    private static double Parameter(double radiusX, double radiusY, double degrees)
    {
        double radians = degrees * Math.PI / 180;
        return Math.Atan2(radiusX * Math.Sin(radians), radiusY * Math.Cos(radians));
    }
}

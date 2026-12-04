using System.Globalization;
using System.Xml.Linq;

namespace Tekium.Commander.Plugin.PptxViewer;

/// <summary>
/// The values a DrawingML geometry is written in terms of: the shape's size and its derived names (<c>w</c>,
/// <c>hc</c>, <c>ss</c>, <c>cd4</c>), its adjustments, and its guides, each a formula over the ones before it.
/// Angles are in 60 000ths of a degree.
/// </summary>
internal sealed class ShapeGuides
{
    /// <summary>Guides a geometry may define; a file with more is not worked out further.</summary>
    internal const int MaxGuides = 1000;

    private readonly Dictionary<string, double> _values = new(StringComparer.Ordinal);

    public ShapeGuides(double width, double height)
    {
        double ss = Math.Min(width, height);
        _values["w"] = width;
        _values["h"] = height;
        _values["l"] = 0;
        _values["t"] = 0;
        _values["r"] = width;
        _values["b"] = height;
        _values["hc"] = width / 2;
        _values["vc"] = height / 2;
        _values["ss"] = ss;
        _values["ls"] = Math.Max(width, height);
        foreach (int d in (int[])[2, 3, 4, 5, 6, 8, 10, 12, 16, 32])
        {
            string n = d.ToString(CultureInfo.InvariantCulture);
            _values["wd" + n] = width / d;
            _values["hd" + n] = height / d;
            _values["ssd" + n] = ss / d;
        }

        _values["cd2"] = 10800000;
        _values["cd4"] = 5400000;
        _values["cd8"] = 2700000;
        _values["3cd4"] = 16200000;
        _values["3cd8"] = 8100000;
        _values["5cd8"] = 13500000;
        _values["7cd8"] = 18900000;
    }

    public double this[string name]
    {
        get => Value(name);
        set => _values[name] = value;
    }

    /// <summary>Reads <c>avLst</c> (the file's adjustments, over the defaults already set) or <c>gdLst</c>.</summary>
    public void Define(XElement? list)
    {
        if (list is null)
        {
            return;
        }

        int count = 0;
        foreach (XElement guide in list.Elements(DrawingNames.A + "gd"))
        {
            if (++count > MaxGuides)
            {
                return;
            }

            if (guide.Attribute("name")?.Value is { } name && guide.Attribute("fmla")?.Value is { } formula)
            {
                _values[name] = Evaluate(formula);
            }
        }
    }

    /// <summary>A number, or the name of a value defined before.</summary>
    public double Value(string token) =>
        _values.TryGetValue(token, out double value) ? value
        : double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) ? number
        : 0;

    /// <summary>One guide formula: an operator and up to three arguments.</summary>
    public double Evaluate(string formula)
    {
        string[] parts = formula.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return 0;
        }

        double x = parts.Length > 1 ? Value(parts[1]) : 0;
        double y = parts.Length > 2 ? Value(parts[2]) : 0;
        double z = parts.Length > 3 ? Value(parts[3]) : 0;
        double result = parts[0] switch
        {
            "*/" => z == 0 ? 0 : x * y / z,
            "+-" => x + y - z,
            "+/" => z == 0 ? 0 : (x + y) / z,
            "?:" => x > 0 ? y : z,
            "abs" => Math.Abs(x),
            "at2" => Math.Atan2(y, x) * 180 / Math.PI * 60000,
            "cat2" => x * Math.Cos(Math.Atan2(z, y)),
            "cos" => x * Math.Cos(Radians(y)),
            "max" => Math.Max(x, y),
            "min" => Math.Min(x, y),
            "mod" => Math.Sqrt((x * x) + (y * y) + (z * z)),
            "pin" => y < x ? x : y > z ? z : y,
            "sat2" => x * Math.Sin(Math.Atan2(z, y)),
            "sin" => x * Math.Sin(Radians(y)),
            "sqrt" => Math.Sqrt(Math.Max(0, x)),
            "tan" => x * Math.Tan(Radians(y)),
            "val" => x,
            _ => 0,
        };
        return double.IsFinite(result) ? result : 0;
    }

    private static double Radians(double angle) => angle / 60000 * Math.PI / 180;
}

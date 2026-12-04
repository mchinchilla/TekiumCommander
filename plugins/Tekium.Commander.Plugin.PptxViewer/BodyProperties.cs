using System.Xml.Linq;

namespace Tekium.Commander.Plugin.PptxViewer;

/// <summary>A text body's <c>bodyPr</c>: insets, anchor, wrapping, direction and fit; null where it says nothing.</summary>
internal sealed record BodyProperties
{
    public static readonly BodyProperties Empty = new();

    public double? Left { get; init; }

    public double? Top { get; init; }

    public double? Right { get; init; }

    public double? Bottom { get; init; }

    public string? Anchor { get; init; }

    public bool? Wrap { get; init; }

    public string? Vertical { get; init; }

    /// <summary>How much the program shrank the text to fit (<c>normAutofit fontScale</c>).</summary>
    public double? FontScale { get; init; }

    /// <summary>How much it closed up the lines (<c>lnSpcReduction</c>).</summary>
    public double? LineReduction { get; init; }

    public BodyProperties Over(BodyProperties lower) => new()
    {
        Left = Left ?? lower.Left,
        Top = Top ?? lower.Top,
        Right = Right ?? lower.Right,
        Bottom = Bottom ?? lower.Bottom,
        Anchor = Anchor ?? lower.Anchor,
        Wrap = Wrap ?? lower.Wrap,
        Vertical = Vertical ?? lower.Vertical,
        FontScale = FontScale ?? lower.FontScale,
        LineReduction = LineReduction ?? lower.LineReduction,
    };

    public static BodyProperties Read(XElement? body)
    {
        if (body is null)
        {
            return Empty;
        }

        XElement? fit = body.Element(DrawingNames.A + "normAutofit");
        string? wrap = body.Attribute("wrap")?.Value;
        return new BodyProperties
        {
            Left = Emu.PointsOf(body, "lIns"),
            Top = Emu.PointsOf(body, "tIns"),
            Right = Emu.PointsOf(body, "rIns"),
            Bottom = Emu.PointsOf(body, "bIns"),
            Anchor = body.Attribute("anchor")?.Value,
            Wrap = wrap is null ? null : wrap != "none",
            Vertical = body.Attribute("vert")?.Value,
            FontScale = fit is null ? null : Emu.Fraction(fit, "fontScale") ?? 1,
            LineReduction = fit is null ? null : Emu.Fraction(fit, "lnSpcReduction") ?? 0,
        };
    }
}

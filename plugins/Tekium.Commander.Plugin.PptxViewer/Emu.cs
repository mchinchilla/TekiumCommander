using System.Globalization;
using System.Xml.Linq;

namespace Tekium.Commander.Plugin.PptxViewer;

/// <summary>DrawingML's units: English metric units for lengths, 60 000ths of a degree for angles, 100 000ths for fractions.</summary>
internal static class Emu
{
    internal const double PerPoint = 12700;

    internal static double Points(long emu) => emu / PerPoint;

    /// <summary>An attribute as a whole number; null when absent or not one.</summary>
    internal static long? Long(XElement? element, string name) =>
        element?.Attribute(name)?.Value is { } text && long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long value)
            ? value
            : null;

    /// <summary>An attribute in English metric units, as points.</summary>
    internal static double? PointsOf(XElement? element, string name) => Long(element, name) is long value ? Points(value) : null;

    /// <summary>An angle attribute, in degrees.</summary>
    internal static double? Degrees(XElement? element, string name) => Long(element, name) is long value ? value / 60000.0 : null;

    /// <summary>A fraction attribute in 100 000ths (or a percentage, <c>50%</c>), as a fraction.</summary>
    internal static double? Fraction(XElement? element, string name)
    {
        string? text = element?.Attribute(name)?.Value;
        if (text is null)
        {
            return null;
        }

        if (text.Length > 0 && text[^1] == '%')
        {
            return double.TryParse(text.AsSpan(0, text.Length - 1), NumberStyles.Float, CultureInfo.InvariantCulture, out double percent)
                ? percent / 100
                : null;
        }

        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value / 100000 : null;
    }

    /// <summary>An on/off attribute: <c>1</c>, <c>true</c> or <c>on</c>.</summary>
    internal static bool? Flag(XElement? element, string name) =>
        element?.Attribute(name)?.Value is { } text ? text is "1" or "true" or "on" : null;
}

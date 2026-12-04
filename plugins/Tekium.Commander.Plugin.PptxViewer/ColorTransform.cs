using System.Xml.Linq;

namespace Tekium.Commander.Plugin.PptxViewer;

/// <summary>
/// Applies DrawingML's colour changes to a colour, in the order the file lists them: luminance and saturation in HSL,
/// tint and shade in linear RGB (as the programs that write them do), alpha as a fraction.
/// </summary>
internal static class ColorTransform
{
    public static uint Apply(uint argb, XElement color)
    {
        double alpha = (argb >> 24) / 255.0;
        double r = ((argb >> 16) & 0xFF) / 255.0;
        double g = ((argb >> 8) & 0xFF) / 255.0;
        double b = (argb & 0xFF) / 255.0;
        foreach (XElement change in color.Elements())
        {
            double value = Emu.Fraction(change, "val") ?? 0;
            switch (change.Name.LocalName)
            {
                case "alpha":
                    alpha = value;
                    break;
                case "alphaMod":
                    alpha *= value;
                    break;
                case "alphaOff":
                    alpha += value;
                    break;
                case "lumMod" or "lumOff" or "satMod" or "satOff" or "hueOff" or "hueMod" or "lum" or "sat" or "hue":
                    (r, g, b) = Hsl(r, g, b, change.Name.LocalName, change);
                    break;
                case "tint":
                    r = FromLinear(1 - ((1 - ToLinear(r)) * value));
                    g = FromLinear(1 - ((1 - ToLinear(g)) * value));
                    b = FromLinear(1 - ((1 - ToLinear(b)) * value));
                    break;
                case "shade":
                    r = FromLinear(ToLinear(r) * value);
                    g = FromLinear(ToLinear(g) * value);
                    b = FromLinear(ToLinear(b) * value);
                    break;
                case "gray":
                    double gray = (0.3 * r) + (0.59 * g) + (0.11 * b);
                    (r, g, b) = (gray, gray, gray);
                    break;
                case "inv":
                    (r, g, b) = (1 - r, 1 - g, 1 - b);
                    break;
                case "comp":
                    double sum = Math.Max(r, Math.Max(g, b)) + Math.Min(r, Math.Min(g, b));
                    (r, g, b) = (sum - r, sum - g, sum - b);
                    break;
                default:
                    break;   // red, green, blue offsets, gamma and the rest: rare, and left as they are
            }
        }

        return (Byte(alpha) << 24) | (Byte(r) << 16) | (Byte(g) << 8) | Byte(b);
    }

    /// <summary>Opaque from 0xRRGGBB.</summary>
    public static uint Opaque(uint rgb) => 0xFF000000 | (rgb & 0xFFFFFF);

    private static (double R, double G, double B) Hsl(double r, double g, double b, string change, XElement element)
    {
        (double h, double s, double l) = ToHsl(r, g, b);
        double value = Emu.Fraction(element, "val") ?? 0;
        switch (change)
        {
            case "lumMod":
                l *= value;
                break;
            case "lumOff":
                l += value;
                break;
            case "lum":
                l = value;
                break;
            case "satMod":
                s *= value;
                break;
            case "satOff":
                s += value;
                break;
            case "sat":
                s = value;
                break;
            case "hueOff":
                h += (Emu.Long(element, "val") ?? 0) / 60000.0 / 360;
                break;
            case "hueMod":
                h *= value;
                break;
            case "hue":
                h = (Emu.Long(element, "val") ?? 0) / 60000.0 / 360;
                break;
            default:
                break;
        }

        h -= Math.Floor(h);
        return FromHsl(h, Math.Clamp(s, 0, 1), Math.Clamp(l, 0, 1));
    }

    internal static (double H, double S, double L) ToHsl(double r, double g, double b)
    {
        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        double l = (max + min) / 2;
        if (max == min)
        {
            return (0, 0, l);
        }

        double d = max - min;
        double s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
        double h = max == r ? ((g - b) / d) + (g < b ? 6 : 0)
            : max == g ? ((b - r) / d) + 2
            : ((r - g) / d) + 4;
        return (h / 6, s, l);
    }

    internal static (double R, double G, double B) FromHsl(double h, double s, double l)
    {
        if (s == 0)
        {
            return (l, l, l);
        }

        double q = l < 0.5 ? l * (1 + s) : l + s - (l * s);
        double p = (2 * l) - q;
        return (Hue(p, q, h + (1.0 / 3)), Hue(p, q, h), Hue(p, q, h - (1.0 / 3)));
    }

    private static double Hue(double p, double q, double t)
    {
        t -= Math.Floor(t);
        return t < 1.0 / 6 ? p + ((q - p) * 6 * t)
            : t < 0.5 ? q
            : t < 2.0 / 3 ? p + ((q - p) * ((2.0 / 3) - t) * 6)
            : p;
    }

    private static double ToLinear(double c) => c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);

    private static double FromLinear(double c) =>
        Math.Clamp(c <= 0.0031308 ? c * 12.92 : (1.055 * Math.Pow(c, 1 / 2.4)) - 0.055, 0, 1);

    private static uint Byte(double value) => (uint)Math.Round(Math.Clamp(value, 0, 1) * 255);
}

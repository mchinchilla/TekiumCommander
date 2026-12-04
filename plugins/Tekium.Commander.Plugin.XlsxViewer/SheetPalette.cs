namespace Tekium.Commander.Plugin.XlsxViewer;

/// <summary>Turns a <see cref="ColorReference"/> into 0xAARRGGBB, with the workbook's theme and indexed colours.</summary>
internal sealed class SheetPalette
{
    /// <summary>The 64 indexed colours spreadsheets have had since the first binary formats (ECMA-376 §18.8.27).</summary>
    internal static readonly uint[] DefaultIndexed =
    [
        0x000000, 0xFFFFFF, 0xFF0000, 0x00FF00, 0x0000FF, 0xFFFF00, 0xFF00FF, 0x00FFFF,
        0x000000, 0xFFFFFF, 0xFF0000, 0x00FF00, 0x0000FF, 0xFFFF00, 0xFF00FF, 0x00FFFF,
        0x800000, 0x008000, 0x000080, 0x808000, 0x800080, 0x008080, 0xC0C0C0, 0x808080,
        0x9999FF, 0x993366, 0xFFFFCC, 0xCCFFFF, 0x660066, 0xFF8080, 0x0066CC, 0xCCCCFF,
        0x000080, 0xFF00FF, 0xFFFF00, 0x00FFFF, 0x800080, 0x800000, 0x008080, 0x0000FF,
        0x00CCFF, 0xCCFFFF, 0xCCFFCC, 0xFFFF99, 0x99CCFF, 0xFF99CC, 0xCC99FF, 0xFFCC99,
        0x3366FF, 0x33CCCC, 0x99CC00, 0xFFCC00, 0xFF9900, 0xFF6600, 0x666699, 0x969696,
        0x003366, 0x339966, 0x003300, 0x333300, 0x993300, 0x993366, 0x333399, 0x333333,
    ];

    private readonly uint[] _theme;
    private readonly uint[] _indexed;

    /// <param name="theme">The theme's colours in the order cells name them: light 1, dark 1, light 2, dark 2, six accents, two links.</param>
    /// <param name="indexed">The workbook's own indexed colours, or the default ones.</param>
    public SheetPalette(uint[] theme, uint[] indexed)
    {
        _theme = theme;
        _indexed = indexed;
    }

    public uint? Resolve(ColorReference? reference)
    {
        if (reference is not { } color)
        {
            return null;
        }

        uint? rgb = color.Rgb
            ?? (color.Theme is int theme && theme >= 0 && theme < _theme.Length ? _theme[theme]
            : color.Indexed is int indexed && indexed >= 0 && indexed < _indexed.Length ? _indexed[indexed]
            : null);   // 64 and 65 are the system's text and window colours: the app's own
        return rgb is uint value ? 0xFF000000 | Tinted(value & 0xFFFFFF, color.Tint) : null;
    }

    /// <summary>Lighter towards white for a positive tint, darker towards black for a negative one, in HSL lightness.</summary>
    internal static uint Tinted(uint rgb, double tint)
    {
        if (tint == 0)
        {
            return rgb;
        }

        double r = (rgb >> 16 & 0xFF) / 255.0;
        double g = (rgb >> 8 & 0xFF) / 255.0;
        double b = (rgb & 0xFF) / 255.0;
        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        double lightness = (max + min) / 2;
        double saturation = max == min ? 0 : lightness < 0.5 ? (max - min) / (max + min) : (max - min) / (2 - max - min);
        double hue = max == min ? 0
            : max == r ? ((g - b) / (max - min) + (g < b ? 6 : 0)) / 6
            : max == g ? ((b - r) / (max - min) + 2) / 6
            : ((r - g) / (max - min) + 4) / 6;
        lightness = tint < 0 ? lightness * (1 + tint) : lightness * (1 - tint) + tint;
        double q = lightness < 0.5 ? lightness * (1 + saturation) : lightness + saturation - lightness * saturation;
        double p = 2 * lightness - q;
        return saturation == 0
            ? Channel(lightness) << 16 | Channel(lightness) << 8 | Channel(lightness)
            : Channel(Hue(p, q, hue + 1.0 / 3)) << 16 | Channel(Hue(p, q, hue)) << 8 | Channel(Hue(p, q, hue - 1.0 / 3));
    }

    private static double Hue(double p, double q, double t)
    {
        t = t < 0 ? t + 1 : t > 1 ? t - 1 : t;
        return t < 1.0 / 6 ? p + (q - p) * 6 * t
            : t < 0.5 ? q
            : t < 2.0 / 3 ? p + (q - p) * (2.0 / 3 - t) * 6
            : p;
    }

    private static uint Channel(double value) => (uint)Math.Clamp(Math.Round(value * 255), 0, 255);
}

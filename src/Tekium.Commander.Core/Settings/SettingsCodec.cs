using System.Text.Json;

namespace Tekium.Commander.Core.Settings;

/// <summary>
/// settings.json to <see cref="AppSettings"/> and back (docs/adr/0028). A file that is not JSON, or not an object of the
/// expected shape, is malformed; a value the app does not know (a newer version's, a typo) falls back to its default
/// and keeps the rest. The names in the file are configuration keys: never translated (invariant 11).
/// </summary>
internal static class SettingsCodec
{
    /// <summary>The version this app writes. Readers ignore it today; it is there for a future migration.</summary>
    public const int Version = 1;

    public static SettingsParseResult Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        SettingsDocument? document;
        try
        {
            document = JsonSerializer.Deserialize(json, SettingsJson.Default.SettingsDocument);
        }
        catch (JsonException exception)
        {
            return new SettingsMalformed(exception.Message);
        }

        if (document is null)
        {
            return new SettingsMalformed("The file holds null, not settings.");
        }

        AppearanceDocument appearance = document.Appearance ?? new AppearanceDocument();
        AppearanceSettings defaults = AppearanceSettings.Default;
        return new AppSettings(new AppearanceSettings(
            MaterialOf(appearance.Material) ?? defaults.Material,
            CornersOf(appearance.Corners) ?? defaults.Corners,
            DensityOf(appearance.Density) ?? defaults.Density));
    }

    public static string Write(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var document = new SettingsDocument
        {
            Version = Version,
            Appearance = new AppearanceDocument
            {
                Material = NameOf(settings.Appearance.Material),
                Corners = NameOf(settings.Appearance.Corners),
                Density = NameOf(settings.Appearance.Density),
            },
        };
        return JsonSerializer.Serialize(document, SettingsJson.Default.SettingsDocument);
    }

    private static WindowMaterial? MaterialOf(string? name) =>
        Is(name, "solid") ? WindowMaterial.Solid
        : Is(name, "translucent") ? WindowMaterial.Translucent
        : Is(name, "blurred") ? WindowMaterial.Blurred
        : null;

    private static CornerStyle? CornersOf(string? name) =>
        Is(name, "rounded") ? CornerStyle.Rounded
        : Is(name, "square") ? CornerStyle.Square
        : null;

    private static RowDensity? DensityOf(string? name) =>
        Is(name, "compact") ? RowDensity.Compact
        : Is(name, "normal") ? RowDensity.Normal
        : Is(name, "comfortable") ? RowDensity.Comfortable
        : null;

    private static string NameOf(WindowMaterial material) => material switch
    {
        WindowMaterial.Solid => "solid",
        WindowMaterial.Translucent => "translucent",
        WindowMaterial.Blurred => "blurred",
        _ => throw new ArgumentOutOfRangeException(nameof(material), material, null),
    };

    private static string NameOf(CornerStyle corners) => corners switch
    {
        CornerStyle.Rounded => "rounded",
        CornerStyle.Square => "square",
        _ => throw new ArgumentOutOfRangeException(nameof(corners), corners, null),
    };

    private static string NameOf(RowDensity density) => density switch
    {
        RowDensity.Compact => "compact",
        RowDensity.Normal => "normal",
        RowDensity.Comfortable => "comfortable",
        _ => throw new ArgumentOutOfRangeException(nameof(density), density, null),
    };

    private static bool Is(string? name, string expected) => string.Equals(name, expected, StringComparison.OrdinalIgnoreCase);
}

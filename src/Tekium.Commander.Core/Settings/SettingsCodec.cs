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
            DensityOf(appearance.Density) ?? defaults.Density))
        {
            Language = IsLanguageTag(document.Language) ? document.Language : null,
            ShowHidden = document.ShowHidden.ValueKind == JsonValueKind.True,
            CheckForUpdates = document.Updates?.Check.ValueKind != JsonValueKind.False,
            UpdateFeed = IsUpdateFeed(document.Updates?.Feed) ? document.Updates!.Feed : null,
        };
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
            Language = settings.Language,
            ShowHidden = JsonSerializer.SerializeToElement(settings.ShowHidden, SettingsJson.Default.Boolean),
            Updates = new UpdatesDocument
            {
                Check = JsonSerializer.SerializeToElement(settings.CheckForUpdates, SettingsJson.Default.Boolean),
                Feed = settings.UpdateFeed,
            },
        };
        return JsonSerializer.Serialize(document, SettingsJson.Default.SettingsDocument);
    }

    /// <summary>
    /// An absolute https URL with a host. Nothing in an update is signed yet: over plain http, or from a folder anyone
    /// can write, whoever is in between could hand over a package (docs/adr/0032).
    /// </summary>
    public static bool IsUpdateFeed(string? feed) =>
        Uri.TryCreate(feed, UriKind.Absolute, out Uri? uri) && uri.Scheme == Uri.UriSchemeHttps && uri.Host.Length > 0;

    /// <summary>
    /// A BCP 47 shaped name: letter-led subtags of 1-8 ASCII letters or digits joined by '-', 35 characters at most.
    /// Anything else (a path, an underscore, a typo) follows the system: the name becomes a catalog file name.
    /// </summary>
    public static bool IsLanguageTag(string? name)
    {
        if (name is not { Length: > 0 and <= 35 } || !char.IsAsciiLetter(name[0]))
        {
            return false;
        }

        int run = 0;
        foreach (char c in name)
        {
            if (c == '-')
            {
                if (run == 0)
                {
                    return false;
                }

                run = 0;
            }
            else if (char.IsAsciiLetterOrDigit(c) && run < 8)
            {
                run++;
            }
            else
            {
                return false;
            }
        }

        return run > 0;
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

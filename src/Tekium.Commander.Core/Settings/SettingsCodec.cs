using System.Text.Json;
using Tekium.Commander.Core.Packing;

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
        (SavedTabs? left, SavedTabs? right) = TabsCodec.Read(document.Tabs ?? default);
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
            Toolbar = ToolbarOf(document.Toolbar),
            Packing = new PackExclusions(
                document.Packing?.SkipDsStore.ValueKind != JsonValueKind.False,
                document.Packing?.SkipAppleDouble.ValueKind != JsonValueKind.False),
            LeftTabs = left,
            RightTabs = right,
            Window = WindowCodec.Read(document.Window ?? default),
            Connections = ConnectionsCodec.Read(document.Connections ?? default),
            Favorites = FavoritesCodec.Read(document.Favorites ?? default),
            FavoritesBar = document.FavoritesBar.ValueKind == JsonValueKind.True,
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
            Toolbar = new ToolbarDocument
            {
                Visible = JsonSerializer.SerializeToElement(settings.Toolbar.Visible, SettingsJson.Default.Boolean),
                Labels = JsonSerializer.SerializeToElement(settings.Toolbar.Labels, SettingsJson.Default.Boolean),
                Buttons = JsonSerializer.SerializeToElement(NamesOf(settings.Toolbar.Buttons), SettingsJson.Default.StringArray),
                Offered = JsonSerializer.SerializeToElement(NamesOf(ToolbarSettings.All), SettingsJson.Default.StringArray),
            },
            Packing = new PackingDocument
            {
                SkipDsStore = JsonSerializer.SerializeToElement(settings.Packing.DesktopServicesStore, SettingsJson.Default.Boolean),
                SkipAppleDouble = JsonSerializer.SerializeToElement(settings.Packing.AppleDouble, SettingsJson.Default.Boolean),
            },
        };
        if (TabsCodec.Write(settings.LeftTabs, settings.RightTabs) is { } tabs)
        {
            document.Tabs = JsonSerializer.SerializeToElement(tabs, SettingsJson.Default.TabsDocument);
        }

        if (WindowCodec.Write(settings.Window) is { } window)
        {
            document.Window = JsonSerializer.SerializeToElement(window, SettingsJson.Default.WindowDocument);
        }

        if (ConnectionsCodec.Write(settings.Connections) is { } connections)
        {
            document.Connections = JsonSerializer.SerializeToElement(connections, SettingsJson.Default.ConnectionDocumentArray);
        }

        if (FavoritesCodec.Write(settings.Favorites) is { } favorites)
        {
            document.Favorites = JsonSerializer.SerializeToElement(favorites, SettingsJson.Default.FavoriteDocumentArray);
        }

        document.FavoritesBar = JsonSerializer.SerializeToElement(settings.FavoritesBar, SettingsJson.Default.Boolean);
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

    /// <summary>The buttons by name, in the order they show; the JSON names are configuration keys (invariant 11).</summary>
    private static readonly (ToolbarButtons Button, string Name)[] ButtonNames =
    [
        (ToolbarButtons.Back, "back"),
        (ToolbarButtons.Forward, "forward"),
        (ToolbarButtons.Up, "up"),
        (ToolbarButtons.Refresh, "refresh"),
        (ToolbarButtons.Copy, "copy"),
        (ToolbarButtons.Move, "move"),
        (ToolbarButtons.NewFolder, "newFolder"),
        (ToolbarButtons.Delete, "delete"),
        (ToolbarButtons.Pack, "pack"),
        (ToolbarButtons.Unpack, "unpack"),
        (ToolbarButtons.TestArchives, "testArchives"),
        (ToolbarButtons.Undo, "undo"),
        (ToolbarButtons.Connections, "connections"),
        (ToolbarButtons.Rename, "rename"),
        (ToolbarButtons.Search, "search"),
        (ToolbarButtons.CompareContent, "compareContent"),
    ];

    /// <summary>What a file without "offered" could choose among: the buttons of docs/adr/0033.</summary>
    private const ToolbarButtons FirstOffered = ToolbarButtons.Back | ToolbarButtons.Forward | ToolbarButtons.Up
        | ToolbarButtons.Refresh | ToolbarButtons.Copy | ToolbarButtons.Move | ToolbarButtons.NewFolder | ToolbarButtons.Delete
        | ToolbarButtons.Undo;

    private static ToolbarSettings ToolbarOf(ToolbarDocument? document)
    {
        ToolbarSettings defaults = ToolbarSettings.Default;
        if (document is null)
        {
            return defaults;
        }

        return new ToolbarSettings(
            BooleanOf(document.Visible) ?? defaults.Visible,
            BooleanOf(document.Labels) ?? defaults.Labels,
            document.Buttons.ValueKind == JsonValueKind.Array ? ButtonsOf(document.Buttons) | NotYetOffered(document.Offered) : defaults.Buttons);
    }

    /// <summary>Buttons newer than the file: its list never had the chance to leave them out, so they show.</summary>
    private static ToolbarButtons NotYetOffered(JsonElement offered) =>
        ToolbarSettings.All & ~(offered.ValueKind == JsonValueKind.Array ? ButtonsOf(offered) : FirstOffered);

    private static ToolbarButtons ButtonsOf(JsonElement names)
    {
        ToolbarButtons buttons = ToolbarButtons.None;
        foreach (JsonElement name in names.EnumerateArray())
        {
            if (name.ValueKind != JsonValueKind.String)
            {
                continue;
            }

            string? text = name.GetString();
            foreach ((ToolbarButtons button, string known) in ButtonNames)
            {
                if (Is(text, known))
                {
                    buttons |= button;
                }
            }
        }

        return buttons;
    }

    private static string[] NamesOf(ToolbarButtons buttons)
    {
        var names = new List<string>(ButtonNames.Length);
        foreach ((ToolbarButtons button, string name) in ButtonNames)
        {
            if (buttons.HasFlag(button))
            {
                names.Add(name);
            }
        }

        return [.. names];
    }

    private static bool? BooleanOf(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => null,
    };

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

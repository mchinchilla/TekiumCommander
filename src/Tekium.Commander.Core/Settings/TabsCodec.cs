using System.Text.Json;
using Tekium.Commander.Abstractions;

namespace Tekium.Commander.Core.Settings;

/// <summary>
/// The "tabs" part of settings.json (docs/adr/0041). Each location is checked on its own, as anything typed in the
/// address bar would be: a bad one is dropped and the current tab follows its own entry, or is the first.
/// </summary>
internal static class TabsCodec
{
    /// <summary>More tabs than anyone keeps on one side; past it the file is not trusted to be the app's.</summary>
    public const int MaxTabsPerSide = 64;

    /// <summary>Archives inside archives, as deep as a location in the file may go.</summary>
    public const int MaxArchiveDepth = 8;

    private const int MaxSchemeLength = 32;

    public static (SavedTabs? Left, SavedTabs? Right) Read(JsonElement tabs) =>
        tabs.ValueKind == JsonValueKind.Object
            ? (SideOf(tabs, "left"), SideOf(tabs, "right"))
            : (null, null);

    public static TabsDocument? Write(SavedTabs? left, SavedTabs? right) =>
        left is null && right is null ? null : new TabsDocument { Left = DocumentOf(left), Right = DocumentOf(right) };

    private static SavedTabs? SideOf(JsonElement tabs, string side)
    {
        if (!tabs.TryGetProperty(side, out JsonElement set) || set.ValueKind != JsonValueKind.Object
            || !set.TryGetProperty("locations", out JsonElement locations) || locations.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        int wanted = set.TryGetProperty("current", out JsonElement current) && current.ValueKind == JsonValueKind.Number
            && current.TryGetInt32(out int index) ? index : 0;
        var kept = new List<VfsPath>();
        int shown = 0;
        int position = 0;
        foreach (JsonElement element in locations.EnumerateArray())
        {
            if (kept.Count == MaxTabsPerSide)
            {
                break;
            }

            if (LocationOf(element, depth: 0) is { } location)
            {
                if (position == wanted)
                {
                    shown = kept.Count;
                }

                kept.Add(location);
            }

            position++;
        }

        return kept.Count == 0 ? null : new SavedTabs([.. kept], shown);
    }

    /// <summary>A location as written by <see cref="DocumentOf(VfsPath)"/>; null when it is not one.</summary>
    public static VfsPath? LocationOf(JsonElement element) => LocationOf(element, depth: 0);

    private static VfsPath? LocationOf(JsonElement element, int depth)
    {
        if (element.ValueKind != JsonValueKind.Object || !IsScheme(StringOf(element, "scheme")) || StringOf(element, "path") is not { Length: > 0 } path)
        {
            return null;
        }

        string scheme = StringOf(element, "scheme")!;
        VfsContainer? container = null;
        if (element.TryGetProperty("archive", out JsonElement archive))
        {
            if (depth == MaxArchiveDepth || LocationOf(archive, depth + 1) is not { } file)
            {
                return null;
            }

            container = new VfsContainer(file);
        }

        bool local = container is null && string.Equals(scheme, VfsPath.LocalScheme, StringComparison.Ordinal);
        if (local ? !Path.IsPathFullyQualified(path) : path[0] != '/')
        {
            return null;
        }

        bool hasServer = element.TryGetProperty("user", out _) || element.TryGetProperty("host", out _) || element.TryGetProperty("port", out _);
        VfsAuthority? authority = null;
        if (hasServer)
        {
            int port = element.TryGetProperty("port", out JsonElement number) && number.ValueKind == JsonValueKind.Number && number.TryGetInt32(out int value) ? value : 0;
            if (local || !VfsAuthority.TryCreate(StringOf(element, "user"), StringOf(element, "host"), port, out authority))
            {
                return null;
            }
        }

        return new VfsPath(scheme, path) { Container = container, Authority = authority };
    }

    /// <summary>A URI scheme (RFC 3986): a letter, then letters, digits, '+', '-' or '.'.</summary>
    private static bool IsScheme(string? scheme)
    {
        if (scheme is not { Length: > 0 and <= MaxSchemeLength } || !char.IsAsciiLetter(scheme[0]))
        {
            return false;
        }

        foreach (char c in scheme)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c is not ('+' or '-' or '.'))
            {
                return false;
            }
        }

        return true;
    }

    private static string? StringOf(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static TabSetDocument? DocumentOf(SavedTabs? tabs)
    {
        if (tabs is null)
        {
            return null;
        }

        var locations = new LocationDocument[tabs.Locations.Count];
        for (int i = 0; i < locations.Length; i++)
        {
            locations[i] = DocumentOf(tabs.Locations[i]);
        }

        return new TabSetDocument { Current = tabs.Current, Locations = locations };
    }

    public static LocationDocument DocumentOf(VfsPath path) => new()
    {
        Scheme = path.Scheme,
        Path = path.Path,
        User = path.Authority?.User,
        Host = path.Authority?.Host,
        Port = path.Authority?.Port,
        Archive = path.Container is { } container ? DocumentOf(container.File) : null,
    };
}

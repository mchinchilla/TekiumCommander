using System.Text.Json;

namespace Tekium.Commander.Core.Settings;

/// <summary>
/// The "connections" array of settings.json (docs/adr/0052). Each entry is checked on its own: a bad one is dropped and
/// the rest kept. A location must have a server and be outside any archive: that is what a connection is.
/// </summary>
internal static class ConnectionsCodec
{
    /// <summary>More servers than anyone keeps; past it the file is not trusted to be the app's.</summary>
    public const int MaxConnections = 256;

    /// <summary>Longer names are cut: the list shows one line each.</summary>
    public const int MaxNameLength = 128;

    public static IReadOnlyList<SavedConnection> Read(JsonElement connections)
    {
        if (connections.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var kept = new List<SavedConnection>();
        foreach (JsonElement element in connections.EnumerateArray())
        {
            if (kept.Count == MaxConnections)
            {
                break;
            }

            if (element.ValueKind == JsonValueKind.Object
                && element.TryGetProperty("name", out JsonElement name) && name.ValueKind == JsonValueKind.String
                && Named(name.GetString()) is { } named
                && element.TryGetProperty("location", out JsonElement location)
                && TabsCodec.LocationOf(location) is { Authority: not null, Container: null } server)
            {
                kept.Add(new SavedConnection(named, server));
            }
        }

        return [.. kept];
    }

    public static ConnectionDocument[]? Write(IReadOnlyList<SavedConnection> connections)
    {
        if (connections.Count == 0)
        {
            return null;
        }

        var documents = new ConnectionDocument[Math.Min(connections.Count, MaxConnections)];
        for (int i = 0; i < documents.Length; i++)
        {
            documents[i] = new ConnectionDocument { Name = Named(connections[i].Name), Location = TabsCodec.DocumentOf(connections[i].Location) };
        }

        return documents;
    }

    /// <summary>The name trimmed and cut to <see cref="MaxNameLength"/>; null when nothing is left.</summary>
    public static string? Named(string? name)
    {
        string trimmed = name?.Trim() ?? string.Empty;
        return trimmed.Length == 0 ? null : trimmed.Length > MaxNameLength ? trimmed[..MaxNameLength] : trimmed;
    }
}

using System.Text.Json;

namespace Tekium.Commander.Core.Settings;

/// <summary>
/// The "favorites" array of settings.json (docs/adr/0056). Each entry is checked on its own: a bad one is dropped and the
/// rest kept. Any location a tab can hold is a favorite's: the disk, a server, inside an archive.
/// </summary>
internal static class FavoritesCodec
{
    /// <summary>More than anyone keeps at hand; past it the file is not trusted to be the app's.</summary>
    public const int MaxFavorites = 256;

    public static IReadOnlyList<SavedFavorite> Read(JsonElement favorites)
    {
        if (favorites.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var kept = new List<SavedFavorite>();
        foreach (JsonElement element in favorites.EnumerateArray())
        {
            if (kept.Count == MaxFavorites)
            {
                break;
            }

            if (element.ValueKind == JsonValueKind.Object
                && element.TryGetProperty("name", out JsonElement name) && name.ValueKind == JsonValueKind.String
                && ConnectionsCodec.Named(name.GetString()) is { } named
                && element.TryGetProperty("location", out JsonElement location)
                && TabsCodec.LocationOf(location) is { } place)
            {
                kept.Add(new SavedFavorite(named, place));
            }
        }

        return [.. kept];
    }

    public static FavoriteDocument[]? Write(IReadOnlyList<SavedFavorite> favorites)
    {
        if (favorites.Count == 0)
        {
            return null;
        }

        var documents = new FavoriteDocument[Math.Min(favorites.Count, MaxFavorites)];
        for (int i = 0; i < documents.Length; i++)
        {
            documents[i] = new FavoriteDocument { Name = ConnectionsCodec.Named(favorites[i].Name), Location = TabsCodec.DocumentOf(favorites[i].Location) };
        }

        return documents;
    }
}

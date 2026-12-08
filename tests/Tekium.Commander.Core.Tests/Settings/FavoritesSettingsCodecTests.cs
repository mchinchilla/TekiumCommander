using Tekium.Commander.Abstractions;
using Tekium.Commander.Core.Settings;
using Xunit;

namespace Tekium.Commander.Core.Tests.Settings;

/// <summary>Favorites in settings.json (docs/adr/0056): a name and any location, and whether the bar shows.</summary>
public sealed class FavoritesSettingsCodecTests
{
    private static readonly string Projects = OperatingSystem.IsWindows() ? @"C:\Users\ana\projects" : "/home/ana/projects";
    private static readonly string Archive = OperatingSystem.IsWindows() ? @"C:\Users\ana\a.zip" : "/home/ana/a.zip";

    [Fact]
    public void NothingSavedIsNoFavoritesAndNoBar()
    {
        AppSettings read = Read("{}");

        Assert.Empty(read.Favorites);
        Assert.False(read.FavoritesBar);
    }

    [Fact]
    public void WhatIsWrittenReadsBackInOrderWithTheBar()
    {
        var favorites = new SavedFavorite[]
        {
            new("Projects", VfsPath.Local(Projects)),
            new("Web", Server("/var/www")),
            new("Docs in a zip", VfsPath.Inside(VfsPath.Local(Archive), "zip") with { Path = "/docs" }),
        };

        AppSettings read = Read(SettingsCodec.Write(AppSettings.Default with { Favorites = favorites, FavoritesBar = true }));

        Assert.Equal(favorites, read.Favorites);
        Assert.True(read.FavoritesBar);
    }

    [Fact]
    public void TheSameFavoritesAreEqualWhateverListHoldsThem()
    {
        SavedFavorite home = new("Home", VfsPath.Local(Projects));

        Assert.Equal(AppSettings.Default with { Favorites = [home] }, AppSettings.Default with { Favorites = new List<SavedFavorite> { home } });
        Assert.NotEqual(AppSettings.Default with { Favorites = [home] }, AppSettings.Default);
        Assert.NotEqual(AppSettings.Default with { FavoritesBar = true }, AppSettings.Default);
    }

    [Fact]
    public void ABadEntryCostsOnlyItself()
    {
        const string json = """
            { "favorites": [
                { "name": "Good", "location": { "scheme": "mem", "path": "/home/ana" } },
                { "name": " ", "location": { "scheme": "mem", "path": "/tmp" } },
                { "location": { "scheme": "mem", "path": "/tmp" } },
                { "name": "Relative", "location": { "scheme": "mem", "path": "tmp" } },
                7,
                { "name": "Also good", "location": { "scheme": "sftp", "path": "/srv", "user": "ana", "host": "web", "port": 22 } }
            ], "favoritesBar": "yes" }
            """;

        AppSettings read = Read(json);

        Assert.Equal(["Good", "Also good"], read.Favorites.Select(favorite => favorite.Name));
        Assert.False(read.FavoritesBar);   // not a boolean: the default
    }

    [Theory]
    [InlineData("""{ "favorites": 3 }""")]
    [InlineData("""{ "favorites": { "name": "x" } }""")]
    public void FavoritesOfTheWrongShapeAreNoneAndTheRestStays(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        AppSettings read = Read(json.Insert(1, """ "showHidden": true, """));

        Assert.Empty(read.Favorites);
        Assert.True(read.ShowHidden);
    }

    [Fact]
    public void FavoritesBeyondTheLimitAreDropped()
    {
        var many = new SavedFavorite[FavoritesCodec.MaxFavorites + 5];
        for (int i = 0; i < many.Length; i++)
        {
            many[i] = new SavedFavorite("f" + i.ToString(System.Globalization.CultureInfo.InvariantCulture), new VfsPath("mem", "/f" + i.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }

        Assert.Equal(FavoritesCodec.MaxFavorites, Read(SettingsCodec.Write(AppSettings.Default with { Favorites = many })).Favorites.Count);
    }

    private static VfsPath Server(string path)
    {
        Assert.True(VfsAuthority.TryCreate("ana", "web", 22, out VfsAuthority? authority));
        return new VfsPath("sftp", path) { Authority = authority };
    }

    private static AppSettings Read(string json) => Assert.IsType<AppSettings>(SettingsCodec.Parse(json).Value);
}

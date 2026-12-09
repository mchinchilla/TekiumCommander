using Tekium.Commander.Abstractions;
using Tekium.Commander.Core.Favorites;
using Tekium.Commander.Core.Settings;
using Xunit;

namespace Tekium.Commander.Core.Tests.Favorites;

/// <summary>Changing the favorites (docs/adr/0056): each change gives a new list; the old one is left as it was.</summary>
public sealed class FavoriteListTests
{
    private static readonly SavedFavorite A = new("a", Mem("/a"));
    private static readonly SavedFavorite B = new("b", Mem("/b"));
    private static readonly SavedFavorite C = new("c", Mem("/c"));

    [Fact]
    public void AddingPutsItAtTheEndNamedAfterItsFolder()
    {
        IReadOnlyList<SavedFavorite> list = FavoriteList.Add([A], Mem("/home/ana/projects"));

        Assert.Equal([A, new SavedFavorite("projects", Mem("/home/ana/projects"))], list);
    }

    [Fact]
    public void AddingAPlaceAlreadyThereChangesNothing()
    {
        IReadOnlyList<SavedFavorite> list = [A, B];

        Assert.Same(list, FavoriteList.Add(list, Mem("/b")));
    }

    [Fact]
    public void AFullListTakesNoMore()
    {
        var full = new SavedFavorite[FavoritesCodec.MaxFavorites];
        for (int i = 0; i < full.Length; i++)
        {
            full[i] = new SavedFavorite("f", Mem("/f" + i.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }

        Assert.Same(full, FavoriteList.Add(full, Mem("/new")));
    }

    [Theory]
    [InlineData(0, "new,a,b")]
    [InlineData(1, "a,new,b")]
    [InlineData(2, "a,b,new")]
    [InlineData(9, "a,b,new")]
    [InlineData(-3, "new,a,b")]
    public void InsertingPutsItWhereItWasDroppedClampedToTheList(int at, string order)
    {
        IReadOnlyList<SavedFavorite> list = FavoriteList.Insert([A, B], Mem("/x/new"), at);

        Assert.Equal(order, string.Join(',', list.Select(favorite => favorite.Name)));
    }

    [Fact]
    public void InsertingAPlaceAlreadyThereOrIntoAFullListChangesNothing()
    {
        IReadOnlyList<SavedFavorite> list = [A, B];
        var full = new SavedFavorite[FavoritesCodec.MaxFavorites];
        Array.Fill(full, A);

        Assert.Same(list, FavoriteList.Insert(list, Mem("/a"), 1));
        Assert.Same(full, FavoriteList.Insert(full, Mem("/new"), 0));
    }

    [Theory]
    [InlineData("/", "mem:///")]
    [InlineData("/home/ana", "ana")]
    public void APlaceIsNamedAfterItsLastFolderAndARootAsShown(string path, string name) =>
        Assert.Equal(name, FavoriteList.NameOf(Mem(path)));

    [Fact]
    public void AServersRootIsNamedAfterTheServerAndAnArchivesRootAfterTheArchive()
    {
        Assert.True(VfsAuthority.TryCreate("ana", "web.example.org", 22, out VfsAuthority? web));

        Assert.Equal("web.example.org", FavoriteList.NameOf(new VfsPath("sftp", "/") { Authority = web }));
        Assert.Equal("a.zip", FavoriteList.NameOf(VfsPath.Inside(Mem("/home/a.zip"), "zip")));
    }

    [Theory]
    [InlineData(0, 2, "b,c,a")]
    [InlineData(2, 0, "c,a,b")]
    [InlineData(1, 1, "a,b,c")]
    [InlineData(0, 9, "b,c,a")]       // past the end: last
    [InlineData(1, -3, "b,a,c")]      // before the start: first
    public void MovingTakesItToItsNewPlace(int from, int to, string order) =>
        Assert.Equal(order, string.Join(',', FavoriteList.Move([A, B, C], from, to).Select(f => f.Name)));

    [Fact]
    public void RenamingTrimsAndAnEmptyNameKeepsTheOld()
    {
        Assert.Equal("Bee", FavoriteList.Rename([A, B], 1, "  Bee ")[1].Name);
        Assert.Equal("b", FavoriteList.Rename([A, B], 1, "   ")[1].Name);
    }

    [Fact]
    public void RelocatingKeepsTheNameAndRemovingTakesItOut()
    {
        Assert.Equal(new SavedFavorite("b", Mem("/z")), FavoriteList.Relocate([A, B], 1, Mem("/z"))[1]);
        Assert.Equal([A, C], FavoriteList.Remove([A, B, C], 1));
    }

    [Fact]
    public void AnIndexOutOfRangeChangesNothing()
    {
        IReadOnlyList<SavedFavorite> list = [A];

        Assert.Same(list, FavoriteList.Move(list, 3, 0));
        Assert.Same(list, FavoriteList.Rename(list, -1, "x"));
        Assert.Same(list, FavoriteList.Relocate(list, 1, Mem("/z")));
        Assert.Same(list, FavoriteList.Remove(list, 1));
    }

    /// <summary>Not the local disk: the same on every system CI runs on.</summary>
    private static VfsPath Mem(string path) => new("mem", path);
}

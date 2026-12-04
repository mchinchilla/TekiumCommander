using Tekium.Commander.Abstractions.Modules;
using Tekium.Commander.Abstractions.Packing;
using Tekium.Commander.Core.Modules;
using Xunit;

namespace Tekium.Commander.Core.Tests;

/// <summary>Packers offered by modules (docs/adr/0042): one a suffix, found by an archive's name, gone with their module.</summary>
public sealed class PackerCatalogTests
{
    [Fact]
    public void PackersAreListedInTheOrderTheyWereOffered()
    {
        var catalog = new ModuleCatalog();

        catalog.Load(new FakeModule("archives") { Packers = [new FakePacker(".zip", "ZIP"), new FakePacker(".tar.gz", "TAR.GZ")] });

        Assert.Equal([".zip", ".tar.gz"], catalog.Packers.Select(p => p.Packer.Suffix));
        Assert.All(catalog.Packers, p => Assert.Equal("archives", p.ModuleId));
    }

    [Fact]
    public void FirstPackerOfASuffixWins()
    {
        var catalog = new ModuleCatalog();
        var loser = new FakeModule("second") { Packers = [new FakePacker(".ZIP")] };
        catalog.Load(new FakeModule("first") { Packers = [new FakePacker(".zip")] });

        catalog.Load(loser);

        Assert.Equal(new SuffixTaken(".ZIP", "first"), Assert.IsType<SuffixTaken>(loser.Results[0].Value));
        Assert.Single(catalog.Packers);
    }

    [Theory]
    [InlineData("zip", "ZIP")]
    [InlineData(".", "ZIP")]
    [InlineData("./zip", "ZIP")]
    [InlineData(".zip", " ")]
    public void APackerNeedsASuffixAndAFormatName(string suffix, string name) =>
        Assert.Throws<ArgumentException>(() => new ModuleCatalog().Load(new FakeModule("bad") { Packers = [new FakePacker(suffix, name)] }));

    [Theory]
    [InlineData("a.tar.gz", ".tar.gz")]
    [InlineData("A.TAR.GZ", ".tar.gz")]
    [InlineData("b.gz", ".gz")]
    [InlineData("c.zip", ".zip")]
    public void AnArchivesNameFindsThePackerOfItsLongestSuffix(string name, string suffix)
    {
        var catalog = new ModuleCatalog();
        catalog.Load(new FakeModule("archives") { Packers = [new FakePacker(".gz"), new FakePacker(".zip"), new FakePacker(".tar.gz")] });

        Assert.True(catalog.TryGetPacker(name, out IArchivePacker? packer));
        Assert.Equal(suffix, packer.Suffix);
    }

    [Theory]
    [InlineData("notes.txt")]
    [InlineData(".zip")]
    [InlineData("a.zip.txt")]
    public void OtherNamesHaveNoPacker(string name)
    {
        var catalog = new ModuleCatalog();
        catalog.Load(new FakeModule("archives") { Packers = [new FakePacker(".zip")] });

        Assert.False(catalog.TryGetPacker(name, out _));
    }

    [Fact]
    public void UnloadingRemovesTheModulesPackers()
    {
        var catalog = new ModuleCatalog();
        catalog.Load(new FakeModule("archives") { Packers = [new FakePacker(".zip")] });
        catalog.Load(new FakeModule("other") { Packers = [new FakePacker(".7z")] });

        catalog.Unload("archives");

        Assert.Equal([".7z"], catalog.Packers.Select(p => p.Packer.Suffix));
        Assert.False(catalog.TryGetPacker("a.zip", out _));
    }

    [Theory]
    [InlineData("backup.tar.gz", "backup")]
    [InlineData("Backup.TGZ", "Backup")]
    [InlineData("a.b.zip", "a.b")]
    [InlineData("notes.txt", "notes.txt")]
    [InlineData(".zip", ".zip")]
    public void AnArchivesStemIsItsNameWithoutItsLongestSuffix(string name, string stem)
    {
        var catalog = new ModuleCatalog();
        catalog.Load(new FakeModule("archives") { Formats = [new(".zip", "zip"), new(".gz", "gz"), new(".tar.gz", "targz"), new(".tgz", "targz")] });

        Assert.Equal(stem, catalog.ArchiveStem(name));
    }
}

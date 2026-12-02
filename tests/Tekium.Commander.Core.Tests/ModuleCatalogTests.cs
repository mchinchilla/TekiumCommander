using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Modules;
using Tekium.Commander.Core.Modules;
using Xunit;

namespace Tekium.Commander.Core.Tests;

public sealed class ModuleCatalogTests
{
    [Fact]
    public void LoadedModuleProviderIsResolvedByScheme()
    {
        var provider = new FakeProvider("zip");
        var catalog = new ModuleCatalog();

        catalog.Load(new FakeModule("tekium.archive", provider));

        Assert.True(catalog.TryGetFileSystem("zip", out IFileSystemProvider? found));
        Assert.Same(provider, found);
    }

    [Fact]
    public void FirstRegistrationOfASchemeWins()
    {
        var first = new FakeProvider("zip");
        var catalog = new ModuleCatalog();
        var winner = new FakeModule("first", first);
        var loser = new FakeModule("second", new FakeProvider("zip"));

        catalog.Load(winner);
        catalog.Load(loser);

        Assert.IsType<Registered>(winner.Results[0].Value);
        SchemeTaken taken = Assert.IsType<SchemeTaken>(loser.Results[0].Value);
        Assert.Equal(new SchemeTaken("zip", "first"), taken);
        Assert.True(catalog.TryGetFileSystem("zip", out IFileSystemProvider? found));
        Assert.Same(first, found);
    }

    [Fact]
    public void SchemesAreCaseInsensitive()
    {
        var catalog = new ModuleCatalog();
        catalog.Load(new FakeModule("m", new FakeProvider("sftp")));

        Assert.True(catalog.TryGetFileSystem("SFTP", out _));
    }

    [Fact]
    public void UnknownSchemeIsNotResolved()
    {
        var catalog = new ModuleCatalog();

        Assert.False(catalog.TryGetFileSystem("file", out IFileSystemProvider? found));
        Assert.Null(found);
    }

    [Fact]
    public void LoadedModulesAreListedInLoadOrder()
    {
        var catalog = new ModuleCatalog();
        catalog.Load(new FakeModule("a"));
        catalog.Load(new FakeModule("b"));

        Assert.Equal(["a", "b"], catalog.ModuleIds);
    }
}

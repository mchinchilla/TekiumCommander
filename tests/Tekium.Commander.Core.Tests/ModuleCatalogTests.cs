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

    [Fact]
    public void UnloadingAModuleRemovesOnlyWhatItRegistered()
    {
        var catalog = new ModuleCatalog();
        catalog.Load(new FakeModule("archive", new FakeProvider("zip")));
        catalog.Load(new FakeModule("remote", new FakeProvider("sftp")));

        Assert.True(catalog.Unload("archive"));

        Assert.False(catalog.TryGetFileSystem("zip", out _));
        Assert.True(catalog.TryGetFileSystem("sftp", out _));
        Assert.Equal(["remote"], catalog.ModuleIds);
    }

    [Fact]
    public void AnUnloadedSchemeCanBeRegisteredAgain()
    {
        var catalog = new ModuleCatalog();
        catalog.Load(new FakeModule("old", new FakeProvider("zip")));
        catalog.Unload("old");
        var reloaded = new FakeProvider("zip");
        var module = new FakeModule("new", reloaded);

        catalog.Load(module);

        Assert.IsType<Registered>(module.Results[0].Value);
        Assert.True(catalog.TryGetFileSystem("zip", out IFileSystemProvider? found));
        Assert.Same(reloaded, found);
    }

    [Fact]
    public void UnloadingTheLoserOfASchemeKeepsTheWinner()
    {
        var winner = new FakeProvider("zip");
        var catalog = new ModuleCatalog();
        catalog.Load(new FakeModule("first", winner));
        catalog.Load(new FakeModule("second", new FakeProvider("zip")));

        catalog.Unload("second");

        Assert.True(catalog.TryGetFileSystem("zip", out IFileSystemProvider? found));
        Assert.Same(winner, found);
    }

    [Fact]
    public void UnloadingAModuleThatIsNotLoadedChangesNothing()
    {
        var catalog = new ModuleCatalog();
        catalog.Load(new FakeModule("a", new FakeProvider("zip")));

        Assert.False(catalog.Unload("b"));
        Assert.True(catalog.TryGetFileSystem("zip", out _));
    }

    [Fact]
    public async Task ReadersSeeAConsistentCatalogWhileModulesLoadAndUnload()
    {
        // Operations resolve providers on the pool while the UI thread loads or unloads plugins.
        var catalog = new ModuleCatalog();
        catalog.Load(new FakeModule("local", new FakeProvider("file")));
        using var stop = new CancellationTokenSource();
        int misses = 0;
        Task reader = Task.Run(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                if (!catalog.TryGetFileSystem("file", out _))
                {
                    Interlocked.Increment(ref misses);
                }
            }
        }, TestContext.Current.CancellationToken);

        for (int i = 0; i < 2000; i++)
        {
            catalog.Load(new FakeModule("p" + i, new FakeProvider("s" + i)));
            catalog.Unload("p" + i);
        }

        await stop.CancelAsync();
        await reader;
        Assert.Equal(0, misses);
        Assert.Equal(["local"], catalog.ModuleIds);
    }
}

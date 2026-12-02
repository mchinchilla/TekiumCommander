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

    [Theory]
    [InlineData("a.zip", "zip")]
    [InlineData("A.ZIP", "zip")]
    [InlineData("b.tar.gz", "tgz")]
    [InlineData("b.gz", "gz")]
    [InlineData("c.tar", "tar")]
    public void AnArchiveIsMatchedByItsLongestSuffixIgnoringCase(string name, string scheme)
    {
        var catalog = new ModuleCatalog();
        catalog.Load(new FakeModule("archives")
        {
            Formats = [new(".zip", "zip"), new(".gz", "gz"), new(".tar.gz", "tgz"), new(".tar", "tar")],
        });

        Assert.True(catalog.TryGetArchiveScheme(name, out string? found));
        Assert.Equal(scheme, found);
    }

    [Theory]
    [InlineData("notes.txt")]
    [InlineData(".zip")]      // a hidden file named only the suffix is not an archive
    [InlineData("zip")]
    public void OtherNamesAreNotArchives(string name)
    {
        var catalog = new ModuleCatalog();
        catalog.Load(new FakeModule("archives") { Formats = [new(".zip", "zip")] });

        Assert.False(catalog.TryGetArchiveScheme(name, out _));
    }

    [Fact]
    public void FirstRegistrationOfASuffixWins()
    {
        var catalog = new ModuleCatalog();
        var loser = new FakeModule("second") { Formats = [new(".ZIP", "other")] };
        catalog.Load(new FakeModule("first") { Formats = [new(".zip", "zip")] });

        catalog.Load(loser);

        Assert.Equal(new SuffixTaken(".ZIP", "first"), Assert.IsType<SuffixTaken>(loser.Results[0].Value));
        Assert.True(catalog.TryGetArchiveScheme("a.zip", out string? scheme));
        Assert.Equal("zip", scheme);
    }

    [Theory]
    [InlineData("zip")]
    [InlineData(".")]
    [InlineData("")]
    [InlineData("./zip")]
    public void ASuffixMustBeADotAndAName(string suffix) =>
        Assert.Throws<ArgumentException>(() => new ModuleCatalog().Load(new FakeModule("bad") { Formats = [new(suffix, "zip")] }));

    [Fact]
    public void UnloadingRemovesTheModulesFormats()
    {
        var catalog = new ModuleCatalog();
        catalog.Load(new FakeModule("archives", new FakeProvider("zip")) { Formats = [new(".zip", "zip")] });

        catalog.Unload("archives");

        Assert.False(catalog.TryGetArchiveScheme("a.zip", out _));
        catalog.Load(new FakeModule("again") { Formats = [new(".zip", "zip2")] });
        Assert.True(catalog.TryGetArchiveScheme("a.zip", out string? scheme));
        Assert.Equal("zip2", scheme);
    }

    [Fact]
    public void AModuleFindsProvidersRegisteredByOthersAfterIt()
    {
        var catalog = new ModuleCatalog();
        var archives = new FakeModule("archives");
        catalog.Load(archives);
        var local = new FakeProvider("file");

        catalog.Load(new FakeModule("local", local));

        Assert.True(archives.Lookup!.TryGet("file", out IFileSystemProvider? found));
        Assert.Same(local, found);
    }

    // ---- remote schemes, prompts and storage (docs/adr/0022) ----

    [Fact]
    public void ARemoteSchemeGivesItsDefaultPortUntilItsModuleIsUnloaded()
    {
        var catalog = new ModuleCatalog();
        var module = new FakeModule("tekium.sftp") { Remotes = [new RemoteScheme("sftp", 22)] };

        catalog.Load(module);

        Assert.IsType<Registered>(module.Results[0].Value);
        Assert.True(catalog.TryGetDefaultPort("SFTP", out int port));
        Assert.Equal(22, port);
        catalog.Unload("tekium.sftp");
        Assert.False(catalog.TryGetDefaultPort("sftp", out _));
    }

    [Fact]
    public void TheFirstRemoteRegistrationOfASchemeWins()
    {
        var catalog = new ModuleCatalog();
        var loser = new FakeModule("second") { Remotes = [new RemoteScheme("sftp", 2222)] };

        catalog.Load(new FakeModule("first") { Remotes = [new RemoteScheme("sftp", 22)] });
        catalog.Load(loser);

        Assert.Equal(new SchemeTaken("sftp", "first"), Assert.IsType<SchemeTaken>(loser.Results[0].Value));
        Assert.True(catalog.TryGetDefaultPort("sftp", out int port));
        Assert.Equal(22, port);
    }

    [Theory]
    [InlineData("", 22)]
    [InlineData("sftp", 0)]
    [InlineData("sftp", 65536)]
    public void AnInvalidRemoteSchemeIsABug(string scheme, int port) =>
        Assert.Throws<ArgumentException>(() => new ModuleCatalog().Load(new FakeModule("m") { Remotes = [new RemoteScheme(scheme, port)] }));

    [Fact]
    public void EveryModuleGetsTheCatalogsPromptsAndAFolderOfItsOwn()
    {
        string root = Path.Combine(Path.GetTempPath(), "tekium-storage");
        var catalog = new ModuleCatalog(new PromptRelay(), root);
        var module = new FakeModule("tekium.sftp");

        catalog.Load(module);

        Assert.Same(catalog.Prompts, module.Registry!.Prompts);
        Assert.Equal(Path.Combine(root, "tekium.sftp"), module.Registry.StorageDirectory);
        Assert.False(Directory.Exists(Path.Combine(root, "tekium.sftp")));   // created by the module, on demand
    }

    [Fact]
    public void WithoutAStorageRootModulesKeepNothingOnDisk()
    {
        var module = new FakeModule("m");
        new ModuleCatalog().Load(module);

        Assert.Null(module.Registry!.StorageDirectory);
    }
}

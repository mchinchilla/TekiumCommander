using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Core.Modules;
using Tekium.Commander.Operations.Search;
using Xunit;

namespace Tekium.Commander.Operations.Tests;

/// <summary>
/// Found files as a folder (docs/adr/0060): each entry under its whole path, with its size and kind as they are now;
/// what is gone since is not listed; a list no longer kept is a folder not found, never an exception.
/// </summary>
public sealed class FoundFileSystemTests
{
    private static (MemoryFileSystem Fs, FoundFileSystem Found) Setup()
    {
        var fs = new MemoryFileSystem();
        fs.AddDirectory("/top");
        fs.AddFile("/top/b.zip", "12345");
        fs.AddDirectory("/top/v1.2");
        fs.AddFile("/top/v1.2/b.zip", "123");
        var catalog = new ModuleCatalog();
        catalog.Load(new MemoryModule(fs));
        var found = new FoundFileSystem(catalog);
        catalog.Load(new FoundModule(found));
        return (fs, found);
    }

    private static async Task<DirectoryListing> ListAsync(FoundFileSystem found, VfsPath folder) =>
        Assert.IsType<Listed>((await found.ListAsync(folder, TestContext.Current.CancellationToken)).Value).Listing;

    [Fact]
    public async Task EachEntryListsUnderItsWholePathWithItsSizeAndKind()
    {
        (MemoryFileSystem fs, FoundFileSystem found) = Setup();
        VfsPath folder = found.Add(new FoundList("*.zip", fs.Path("/top"), [fs.Path("/top/b.zip"), fs.Path("/top/v1.2/b.zip"), fs.Path("/top/v1.2")]));

        using DirectoryListing listing = await ListAsync(found, folder);

        Assert.Equal(FoundFileSystem.SchemeName, folder.Scheme);
        Assert.Equal(3, listing.Count);
        Assert.Equal(["mem:///top/b.zip", "mem:///top/v1.2/b.zip", "mem:///top/v1.2"], [listing.GetName(0), listing.GetName(1), listing.GetName(2)]);
        Assert.Equal(5, listing[0].Size);
        Assert.Equal(3, listing[1].Size);
        Assert.Equal(FileEntryKind.Directory, listing[2].Kind);
    }

    [Fact]
    public async Task ANameResolvesToWhereTheEntryReallyIs()
    {
        (MemoryFileSystem fs, FoundFileSystem found) = Setup();
        VfsPath folder = found.Add(new FoundList("*.zip", fs.Path("/top"), [fs.Path("/top/b.zip"), fs.Path("/top/v1.2/b.zip")]));

        Assert.True(found.TryResolve(folder, "mem:///top/v1.2/b.zip", out VfsPath? real));
        Assert.Equal(fs.Path("/top/v1.2/b.zip"), real);
        Assert.False(found.TryResolve(folder, "b.zip", out _));
        Assert.True(found.TryGet(folder, out FoundList? list));
        Assert.Equal(fs.Path("/top"), list.Origin);
        Assert.Equal("*.zip", list.Title);
    }

    [Fact]
    public async Task WhatIsGoneSinceIsNotListedAgain()
    {
        (MemoryFileSystem fs, FoundFileSystem found) = Setup();
        VfsPath folder = found.Add(new FoundList("*.zip", fs.Path("/top"), [fs.Path("/top/b.zip"), fs.Path("/top/v1.2/b.zip")]));
        Assert.IsType<Deleted>((await fs.DeleteAsync(fs.Path("/top/b.zip"), TestContext.Current.CancellationToken)).Value);

        using DirectoryListing listing = await ListAsync(found, folder);

        Assert.Equal(1, listing.Count);
        Assert.Equal("mem:///top/v1.2/b.zip", listing.GetName(0));
    }

    [Fact]
    public async Task AListNoLongerKeptOrNeverMadeIsNotFound()
    {
        (MemoryFileSystem fs, FoundFileSystem found) = Setup();
        VfsPath first = found.Add(new FoundList("a", fs.Path("/top"), [fs.Path("/top/b.zip")]));
        for (int i = 0; i < FoundFileSystem.Kept; i++)
        {
            found.Add(new FoundList("more", fs.Path("/top"), []));
        }

        CancellationToken ct = TestContext.Current.CancellationToken;
        Assert.IsType<NotFound>((await found.ListAsync(first, ct)).Value);
        Assert.IsType<NotFound>((await found.ListAsync(new VfsPath(FoundFileSystem.SchemeName, "/"), ct)).Value);
        Assert.IsType<NotFound>((await found.ListAsync(new VfsPath(FoundFileSystem.SchemeName, "/nine"), ct)).Value);
        Assert.IsType<NotFound>((await found.StatAsync(first, ct)).Value);
        Assert.IsType<NotFound>((await found.OpenReadAsync(first, ct)).Value);
    }

    [Fact]
    public async Task AnEntryFoundTwiceIsListedOnce()
    {
        // Places that overlap ("/top;/top/v1.2") find the same file twice.
        (MemoryFileSystem fs, FoundFileSystem found) = Setup();
        var list = new FoundList("*.zip", fs.Path("/top"), [fs.Path("/top/v1.2/b.zip"), fs.Path("/top/b.zip"), fs.Path("/top/v1.2/b.zip")]);
        VfsPath folder = found.Add(list);

        using DirectoryListing listing = await ListAsync(found, folder);

        Assert.Equal([fs.Path("/top/v1.2/b.zip"), fs.Path("/top/b.zip")], list.Items);
        Assert.Equal(2, listing.Count);
    }

    [Fact]
    public async Task AHiddenEntryFoundIsShownWhateverThePanelHides()
    {
        var hidden = new HiddenFiles();
        var catalog = new ModuleCatalog();
        catalog.Load(new MemoryModule(hidden));
        var found = new FoundFileSystem(catalog);
        VfsPath folder = found.Add(new FoundList(".*", new VfsPath(hidden.Scheme, "/"), [new VfsPath(hidden.Scheme, "/.env")]));

        using DirectoryListing listing = await ListAsync(found, folder);

        Assert.Equal(1, listing.Count);
        Assert.Equal(FileEntryAttributes.ReadOnly, listing[0].Attributes);   // hidden dropped, the rest kept
    }

    /// <summary>A file system whose every entry is a hidden, read-only file.</summary>
    private sealed class HiddenFiles : IFileSystemProvider
    {
        public string Scheme => "hid";

        public FileSystemCapabilities Capabilities => FileSystemCapabilities.Attributes;

        public ValueTask<ListResult> ListAsync(VfsPath path, CancellationToken cancellationToken) =>
            ValueTask.FromResult<ListResult>(new Abstractions.Listing.NotFound(path));

        public ValueTask<StatResult> StatAsync(VfsPath path, CancellationToken cancellationToken) =>
            ValueTask.FromResult<StatResult>(new Found(new EntrySnapshot(
                path, FileEntryKind.File, FileEntryAttributes.Hidden | FileEntryAttributes.ReadOnly, 1, 0, null, null)));

        public ValueTask<OpenReadResult> OpenReadAsync(VfsPath path, CancellationToken cancellationToken) =>
            ValueTask.FromResult<OpenReadResult>(new Abstractions.Listing.NotFound(path));
    }

    [Fact]
    public async Task AnEmptyListIsAnEmptyFolder()
    {
        (MemoryFileSystem fs, FoundFileSystem found) = Setup();
        VfsPath folder = found.Add(new FoundList("nothing", fs.Path("/top"), []));

        using DirectoryListing listing = await ListAsync(found, folder);

        Assert.Equal(0, listing.Count);
        Assert.IsType<Found>((await found.StatAsync(folder, TestContext.Current.CancellationToken)).Value);
    }
}

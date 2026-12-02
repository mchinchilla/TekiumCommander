using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Listing;
using Xunit;

namespace Tekium.Commander.FileSystem.Tests;

public sealed class LocalFileSystemProviderTests
{
    [Fact]
    public async Task ListsThroughThePort()
    {
        using var temp = new TempDirectory();
        temp.File("one");
        var provider = new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs());

        ListResult result = await provider.ListAsync(VfsPath.Local(temp.Path), TestContext.Current.CancellationToken);

        using DirectoryListing listing = Assert.IsType<Listed>(result.Value).Listing;
        Assert.Equal("one", listing.GetName(0));
    }

    [Fact]
    public async Task NamesFirstGivesNamesAndFoldersWithMetadataPending()
    {
        using var temp = new TempDirectory();
        temp.File("one");
        temp.File(".dot");
        temp.Directory("sub");
        var provider = new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs(), DirectoryReaders.NamesForCurrentOs());

        ListResult result = await provider.ListNamesAsync(VfsPath.Local(temp.Path), TestContext.Current.CancellationToken);

        using DirectoryListing listing = Assert.IsType<Listed>(result.Value).Listing;
        var byName = Enumerable.Range(0, listing.Count).ToDictionary(listing.GetName, i => listing[i]);
        Assert.Equal(3, byName.Count);
        Assert.True(byName["sub"].IsDirectory);
        Assert.False(byName["one"].IsDirectory);
        if (OperatingSystem.IsWindows())
        {
            // Metadata comes with the enumeration on Windows: names-first is the full listing.
            Assert.False(listing.HasPendingMetadata);
        }
        else
        {
            Assert.True(listing.HasPendingMetadata);
            Assert.True((byName[".dot"].Attributes & FileEntryAttributes.Hidden) != 0);
            Assert.True((byName["one"].Attributes & FileEntryAttributes.MetadataPending) != 0);
        }
    }

    [Fact]
    public async Task ForeignSchemeIsABug()
    {
        var provider = new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs());

        await Assert.ThrowsAsync<ArgumentException>(
            async () => await provider.ListAsync(new VfsPath("zip", "/a.zip"), TestContext.Current.CancellationToken));
    }
}

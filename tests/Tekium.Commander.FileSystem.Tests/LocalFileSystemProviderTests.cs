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
    public async Task ForeignSchemeIsABug()
    {
        var provider = new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs());

        await Assert.ThrowsAsync<ArgumentException>(
            async () => await provider.ListAsync(new VfsPath("zip", "/a.zip"), TestContext.Current.CancellationToken));
    }
}

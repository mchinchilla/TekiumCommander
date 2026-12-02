using System.Runtime.CompilerServices;
using System.Text;
using Tekium.Commander.Abstractions.Listing;
using Xunit;

namespace Tekium.Commander.Abstractions.Tests;

public sealed class DirectoryListingTests
{
    private static readonly VfsPath Root = VfsPath.Local("/tmp/x");

    [Fact]
    public void FileEntryIsTwentyFourBytes() => Assert.Equal(24, Unsafe.SizeOf<FileEntry>());

    [Theory]
    [InlineData("readme.md")]
    [InlineData("informe año 2026.pdf")]
    [InlineData("報告書.txt")]
    [InlineData("🚀 launch.sh")]
    [InlineData("")]
    public void Utf16NamesRoundTrip(string name)
    {
        using var builder = new DirectoryListingBuilder();
        builder.Add(name.AsSpan(), FileEntryKind.File, FileEntryAttributes.None, 1, 2);
        using DirectoryListing listing = builder.Build(Root);

        Assert.Equal(name, listing.GetName(0));
        Assert.True(listing.GetNameUtf8(0).SequenceEqual(Encoding.UTF8.GetBytes(name)));
    }

    [Fact]
    public void Utf8NamesRoundTrip()
    {
        using var builder = new DirectoryListingBuilder();
        builder.Add("café"u8, FileEntryKind.Directory, FileEntryAttributes.Hidden, 0, 0);
        using DirectoryListing listing = builder.Build(Root);

        Assert.Equal("café", listing.GetName(0));
        Assert.True(listing[0].IsDirectory);
        Assert.Equal(FileEntryAttributes.Hidden, listing[0].Attributes);
    }

    [Fact]
    public void EntriesSurviveChunkBoundaries()
    {
        // 20 000 entries cross several 4 096-entry chunks; ~40-byte names cross several 64 KiB name chunks.
        const int count = 20_000;
        using var builder = new DirectoryListingBuilder();
        for (int i = 0; i < count; i++)
        {
            builder.Add(NameFor(i).AsSpan(), FileEntryKind.File, FileEntryAttributes.None, i, i * 10L);
        }

        using DirectoryListing listing = builder.Build(Root);

        Assert.Equal(count, listing.Count);
        for (int i = 0; i < count; i++)
        {
            Assert.Equal(NameFor(i), listing.GetName(i));
            Assert.Equal(i, listing[i].Size);
            Assert.Equal(i * 10L, listing[i].LastWriteUtcTicks);
        }
    }

    [Fact]
    public void BuildTransfersOwnershipAndResetsTheBuilder()
    {
        using var builder = new DirectoryListingBuilder();
        builder.Add("a".AsSpan(), FileEntryKind.File, FileEntryAttributes.None, 0, 0);
        using DirectoryListing first = builder.Build(Root);
        builder.Add("b".AsSpan(), FileEntryKind.File, FileEntryAttributes.None, 0, 0);
        using DirectoryListing second = builder.Build(Root);

        Assert.Equal(0, builder.Count);
        Assert.Equal("a", first.GetName(0));
        Assert.Equal("b", second.GetName(0));
        Assert.Equal(Root, second.Path);
    }

    [Fact]
    public void AccessAfterDisposeIsABug()
    {
        using var builder = new DirectoryListingBuilder();
        builder.Add("a".AsSpan(), FileEntryKind.File, FileEntryAttributes.None, 0, 0);
        DirectoryListing listing = builder.Build(Root);
        listing.Dispose();
        listing.Dispose();

        Assert.Throws<ObjectDisposedException>(() => listing.GetName(0));
    }

    [Fact]
    public void IndexOutOfRangeIsABug()
    {
        using var builder = new DirectoryListingBuilder();
        using DirectoryListing listing = builder.Build(Root);

        Assert.Throws<ArgumentOutOfRangeException>(() => listing.GetName(0));
    }

    [Fact]
    public void LinkToDirectoryCountsAsDirectory()
    {
        using var builder = new DirectoryListingBuilder();
        builder.Add("l".AsSpan(), FileEntryKind.SymbolicLink, FileEntryAttributes.LinkToDirectory, 0, 0);
        builder.Add("f".AsSpan(), FileEntryKind.SymbolicLink, FileEntryAttributes.None, 0, 0);
        using DirectoryListing listing = builder.Build(Root);

        Assert.True(listing[0].IsDirectory);
        Assert.False(listing[1].IsDirectory);
    }

    private static string NameFor(int i) => $"entry-{i:D6}-ñandú-{new string('x', i % 23)}";
}

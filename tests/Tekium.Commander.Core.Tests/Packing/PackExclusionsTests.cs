using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Core.Packing;
using Xunit;

namespace Tekium.Commander.Core.Tests.Packing;

/// <summary>What macOS leaves beside the user's files, kept out of an archive (docs/adr/0047).</summary>
public sealed class PackExclusionsTests
{
    [Theory]
    [InlineData(".DS_Store")]
    [InlineData(".ds_store")]   // a case-insensitive volume answers to either spelling
    public void TheFinderFolderFileIsLeftOut(string name) =>
        Assert.True(new PackExclusions(DesktopServicesStore: true, AppleDouble: false).Excludes(name, FileEntryKind.File));

    [Fact]
    public void AFolderNamedLikeTheFinderFileIsTheUsers() =>
        Assert.False(PackExclusions.MacMetadata.Excludes(".DS_Store", FileEntryKind.Directory));

    [Theory]
    [InlineData("._photo.jpg", FileEntryKind.File)]
    [InlineData("__MACOSX", FileEntryKind.Directory)]
    [InlineData("__macosx", FileEntryKind.Directory)]
    public void AppleDoubleFilesAndTheirFolderAreLeftOut(string name, FileEntryKind kind) =>
        Assert.True(new PackExclusions(DesktopServicesStore: false, AppleDouble: true).Excludes(name, kind));

    [Theory]
    [InlineData("._", FileEntryKind.File)]          // nothing after the prefix: no file it could shadow
    [InlineData("__MACOSX", FileEntryKind.File)]    // only the folder is Archive Utility's
    [InlineData("._notes", FileEntryKind.Directory)]
    [InlineData("_.photo.jpg", FileEntryKind.File)]
    [InlineData("a.DS_Store", FileEntryKind.File)]
    [InlineData("photo.jpg", FileEntryKind.File)]
    public void TheUsersOwnFilesStay(string name, FileEntryKind kind) =>
        Assert.False(PackExclusions.MacMetadata.Excludes(name, kind));

    [Fact]
    public void EachOptionLeavesOutOnlyItsOwn()
    {
        var store = new PackExclusions(DesktopServicesStore: true, AppleDouble: false);
        var appleDouble = new PackExclusions(DesktopServicesStore: false, AppleDouble: true);

        Assert.False(store.Excludes("._photo.jpg", FileEntryKind.File));
        Assert.False(store.Excludes("__MACOSX", FileEntryKind.Directory));
        Assert.False(appleDouble.Excludes(".DS_Store", FileEntryKind.File));
    }

    [Fact]
    public void NoneLeavesOutNothing()
    {
        Assert.False(PackExclusions.None.Excludes(".DS_Store", FileEntryKind.File));
        Assert.False(PackExclusions.None.Excludes("._photo.jpg", FileEntryKind.File));
        Assert.False(PackExclusions.None.Excludes("__MACOSX", FileEntryKind.Directory));
        Assert.False(PackExclusions.None.Any);
        Assert.True(PackExclusions.MacMetadata.Any);
    }
}

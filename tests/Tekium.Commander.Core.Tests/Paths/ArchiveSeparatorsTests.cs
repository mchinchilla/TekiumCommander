using Tekium.Commander.Abstractions;
using Tekium.Commander.Core.Paths;
using Xunit;

namespace Tekium.Commander.Core.Tests.Paths;

/// <summary>
/// Inside an archive on a local disk, the location box uses the disk's separator: on Windows the inner path is shown
/// with '\' like the rest of it, and typed back with either. The rules are passed in, so both run on any OS.
/// </summary>
public sealed class ArchiveSeparatorsTests
{
    private static readonly VfsPath Zip = new("file", @"C:\u\a.zip");

    private static VfsPath InZip(string inner) => new("zip", inner) { Container = new VfsContainer(Zip) };

    [Theory]
    [InlineData("/", @"C:\u\a.zip")]
    [InlineData("/docs", @"C:\u\a.zip\docs")]
    [InlineData("/docs/x.txt", @"C:\u\a.zip\docs\x.txt")]
    public void OnWindowsTheInnerPathIsShownWithBackslashes(string inner, string shown) =>
        Assert.Equal(shown, VfsPaths.Display(InZip(inner), windows: true));

    [Fact]
    public void OnWindowsANestedArchiveIsShownWithBackslashesThroughout()
    {
        VfsPath inner = VfsPaths.Child(VfsPath.Inside(VfsPaths.Child(VfsPath.Inside(Zip, "zip"), "b.tar"), "tar"), "c");

        Assert.Equal(@"C:\u\a.zip\b.tar\c", VfsPaths.Display(inner, windows: true));
    }

    [Fact]
    public void AnArchiveOnAnotherFileSystemKeepsItsSlashesEvenOnWindows() =>
        Assert.Equal(
            "mem:///x/a.zip/docs",
            VfsPaths.Display(new VfsPath("zip", "/docs") { Container = new VfsContainer(new VfsPath("mem", "/x/a.zip")) }, windows: true));

    [Fact]
    public void ElsewhereTheInnerPathKeepsItsSlashes() =>
        Assert.Equal("/u/a.zip/docs/x.txt", VfsPaths.Display(new VfsPath("zip", "/docs/x.txt") { Container = new VfsContainer(new VfsPath("file", "/u/a.zip")) }, windows: false));

    [Theory]
    [InlineData(@"C:\u\a.zip\docs\x.txt", "/docs/x.txt")]
    [InlineData(@"C:\u\a.zip/docs/x.txt", "/docs/x.txt")]
    [InlineData(@"C:\u\a.zip\docs/x.txt", "/docs/x.txt")]
    [InlineData(@"c:\U\A.ZIP\docs", "/docs")]   // Windows names ignore case
    [InlineData(@"C:\u\a.zip", "/")]
    [InlineData(@"C:\u\a.zip\", "/")]
    public void OnWindowsEitherSeparatorTypedStaysInTheArchive(string typed, string inner) =>
        Assert.Equal(InZip(inner), Typed(InZip("/x"), typed, windows: true));

    [Fact]
    public void OnWindowsANameThatOnlyStartsLikeTheArchiveLeavesIt() =>
        Assert.Equal(new VfsPath("file", @"C:\u\a.zipper"), Typed(InZip("/x"), @"C:\u\a.zipper", windows: true));

    [Fact]
    public void OnWindowsWhatIsShownInANestedArchiveTypesBackToIt()
    {
        VfsPath inner = VfsPaths.Child(VfsPath.Inside(VfsPaths.Child(VfsPath.Inside(Zip, "zip"), "b.tar"), "tar"), "c");

        Assert.Equal(inner, Typed(inner, VfsPaths.Display(inner, windows: true), windows: true));
    }

    [Fact]
    public void ElsewhereABackslashIsPartOfAName()
    {
        VfsPath zip = new("file", "/u/a.zip");
        VfsPath current = new("zip", "/x") { Container = new VfsContainer(zip) };

        Assert.Equal(new VfsPath("file", @"/u/a.zip\docs"), Typed(current, @"/u/a.zip\docs", windows: false));
    }

    private static VfsPath Typed(VfsPath current, string typed, bool windows) =>
        Assert.IsType<TypedPath>(VfsPaths.FromTyped(current, typed, new AddressDefaults("me", new NoRemoteSchemes()), windows).Value).Path;
}

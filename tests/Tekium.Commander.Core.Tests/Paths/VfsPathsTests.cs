using Tekium.Commander.Abstractions;
using Tekium.Commander.Core.Paths;
using Xunit;

namespace Tekium.Commander.Core.Tests.Paths;

public sealed class VfsPathsTests
{
    [Theory]
    [InlineData("/a/b/c", "/a/b", "c")]
    [InlineData("/a", "/", "a")]
    [InlineData("/a/b/", "/a", "b")]
    public void UnixLocalParent(string path, string parent, string child)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix path rules.");
        Assert.True(VfsPaths.TryGetParent(VfsPath.Local(path), out VfsPath up, out string? name));
        Assert.Equal(VfsPath.Local(parent), up);
        Assert.Equal(child, name);
    }

    [Theory]
    [InlineData(@"C:\a\b", @"C:\a", "b")]
    [InlineData(@"C:\a", @"C:\", "a")]
    [InlineData(@"\\server\share\dir", @"\\server\share", "dir")]   // .NET's root of a share ends without a backslash
    public void WindowsLocalParent(string path, string parent, string child)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows path rules.");
        Assert.True(VfsPaths.TryGetParent(VfsPath.Local(path), out VfsPath up, out string? name));
        Assert.Equal(VfsPath.Local(parent), up);
        Assert.Equal(child, name);
    }

    [Fact]
    public void LocalRootHasNoParent()
    {
        string root = OperatingSystem.IsWindows() ? @"C:\" : "/";
        Assert.False(VfsPaths.TryGetParent(VfsPath.Local(root), out _, out _));
    }

    [Theory]
    [InlineData("/docs/a.txt", "/docs", "a.txt")]
    [InlineData("/docs", "/", "docs")]
    public void VirtualSchemesUseForwardSlashes(string path, string parent, string child)
    {
        Assert.True(VfsPaths.TryGetParent(new VfsPath("zip", path), out VfsPath up, out string? name));
        Assert.Equal(new VfsPath("zip", parent), up);
        Assert.Equal(child, name);
    }

    [Fact]
    public void VirtualRootHasNoParent() => Assert.False(VfsPaths.TryGetParent(new VfsPath("sftp", "/"), out _, out _));

    [Fact]
    public void ChildOfVirtualRoot() => Assert.Equal(new VfsPath("zip", "/a"), VfsPaths.Child(new VfsPath("zip", "/"), "a"));

    [Fact]
    public void ChildOfVirtualDirectory() => Assert.Equal(new VfsPath("zip", "/a/b"), VfsPaths.Child(new VfsPath("zip", "/a"), "b"));

    [Fact]
    public void ChildOfLocalDirectory()
    {
        string dir = OperatingSystem.IsWindows() ? @"C:\data" : "/data";
        string expected = OperatingSystem.IsWindows() ? @"C:\data\x" : "/data/x";
        Assert.Equal(VfsPath.Local(expected), VfsPaths.Child(VfsPath.Local(dir), "x"));
    }

    [Theory]
    [InlineData("/a/b", "/a/b", true)]
    [InlineData("/a/b/c", "/a/b", true)]
    [InlineData("/a/B/c", "/a/b", true)]
    [InlineData("/a/bc", "/a/b", false)]
    [InlineData("/a", "/a/b", false)]
    [InlineData("/x/b", "/a/b", false)]
    [InlineData("/a/b/", "/a/b", true)]
    [InlineData("/anything", "/", true)]
    public void IsSameOrUnderIgnoresCaseAndRespectsSegments(string path, string ancestor, bool expected) =>
        Assert.Equal(expected, VfsPaths.IsSameOrUnder(new VfsPath("mem", path), new VfsPath("mem", ancestor)));

    /// <summary>Shift+F6 (docs/adr/0053): a place inside a renamed folder follows it to its new name.</summary>
    [Theory]
    [InlineData("/a/b", "/a/b", "/a/c", "/a/c")]
    [InlineData("/a/b/x/y", "/a/b", "/a/c", "/a/c/x/y")]
    [InlineData("/a/B/x", "/a/b", "/a/c", "/a/c/x")]
    [InlineData("/a/bc", "/a/b", "/a/c", null)]
    [InlineData("/a", "/a/b", "/a/c", null)]
    [InlineData("/a/b/", "/a/b", "/a/B", "/a/B")]
    public void RebaseMovesWhatIsInsideTheRenamedEntry(string path, string from, string to, string? expected) =>
        Assert.Equal(
            expected is null ? null : new VfsPath("mem", expected),
            VfsPaths.Rebase(new VfsPath("mem", path), new VfsPath("mem", from), new VfsPath("mem", to)));

    [Fact]
    public void RebaseFollowsAnArchiveWhoseFileWasRenamedOrMoved()
    {
        VfsPath inside = VfsPath.Inside(new VfsPath("mem", "/a/b/x.zip"), "zip") with { Path = "/docs" };

        VfsPath? renamedFile = VfsPaths.Rebase(inside, new VfsPath("mem", "/a/b/x.zip"), new VfsPath("mem", "/a/b/y.zip"));
        VfsPath? renamedFolder = VfsPaths.Rebase(inside, new VfsPath("mem", "/a/b"), new VfsPath("mem", "/a/c"));

        Assert.Equal(VfsPath.Inside(new VfsPath("mem", "/a/b/y.zip"), "zip") with { Path = "/docs" }, renamedFile);
        Assert.Equal(VfsPath.Inside(new VfsPath("mem", "/a/c/x.zip"), "zip") with { Path = "/docs" }, renamedFolder);
        Assert.Null(VfsPaths.Rebase(inside, new VfsPath("mem", "/a/other"), new VfsPath("mem", "/a/c")));
    }

    [Fact]
    public void RebaseLeavesOtherFileSystemsAlone() =>
        Assert.Null(VfsPaths.Rebase(new VfsPath("zip", "/a/b"), new VfsPath("mem", "/a/b"), new VfsPath("mem", "/a/c")));

    [Fact]
    public void DifferentSchemesAreNeverUnderEachOther() =>
        Assert.False(VfsPaths.IsSameOrUnder(new VfsPath("zip", "/a/b"), new VfsPath("mem", "/a")));

    private static readonly string Home = OperatingSystem.IsWindows() ? @"C:\home\u" : "/home/u";
    private static readonly VfsPath Archive = VfsPath.Local(Path.Join(Home, "a.zip"));

    /// <summary>The archive as the location box shows it, then what follows, with the disk's separator (ArchiveSeparatorsTests).</summary>
    private static string Shown(string rest) => Path.Join(Home, "a.zip") + (OperatingSystem.IsWindows() ? rest.Replace('/', '\\') : rest);

    [Fact]
    public void TheParentOfAnArchivesRootIsTheFolderHoldingTheArchive()
    {
        VfsPath root = VfsPath.Inside(Archive, "zip");

        Assert.True(VfsPaths.TryGetParent(root, out VfsPath parent, out string? child));
        Assert.Equal(VfsPath.Local(Home), parent);
        Assert.Equal("a.zip", child);
    }

    [Fact]
    public void InsideAnArchivePathsKeepTheirContainer()
    {
        VfsPath inner = VfsPaths.Child(VfsPaths.Child(VfsPath.Inside(Archive, "zip"), "docs"), "x.txt");

        Assert.Equal(new VfsPath("zip", "/docs/x.txt") { Container = new VfsContainer(Archive) }, inner);
        Assert.True(VfsPaths.TryGetParent(inner, out VfsPath parent, out string? child));
        Assert.Equal(new VfsPath("zip", "/docs") { Container = new VfsContainer(Archive) }, parent);
        Assert.Equal("x.txt", child);
    }

    [Fact]
    public void AnArchiveInsideAnArchiveGoesBackToTheOuterOne()
    {
        VfsPath outerFolder = VfsPaths.Child(VfsPath.Inside(Archive, "zip"), "nested");
        VfsPath inner = VfsPath.Inside(VfsPaths.Child(outerFolder, "b.tar"), "tar");

        Assert.True(VfsPaths.TryGetParent(inner, out VfsPath parent, out string? child));
        Assert.Equal(outerFolder, parent);
        Assert.Equal("b.tar", child);
    }

    [Fact]
    public void TheSamePathInTwoArchivesIsNotTheSamePath() =>
        Assert.NotEqual(
            new VfsPath("zip", "/a") { Container = new VfsContainer(Archive) },
            new VfsPath("zip", "/a") { Container = new VfsContainer(VfsPath.Local(Path.Join(Home, "b.zip"))) });

    [Fact]
    public void AnArchivesContentIsUnderTheFoldersAboveTheArchive()
    {
        VfsPath inner = new("zip", "/docs") { Container = new VfsContainer(Archive) };

        string above = Path.GetDirectoryName(Home)!;
        Assert.True(VfsPaths.IsSameOrUnder(inner, VfsPath.Local(Home)));
        Assert.True(VfsPaths.IsSameOrUnder(inner, VfsPath.Local(above)));
        Assert.False(VfsPaths.IsSameOrUnder(inner, VfsPath.Local(Path.Join(above, "other"))));
        Assert.False(VfsPaths.IsSameOrUnder(VfsPath.Local(Home), inner));
    }

    [Fact]
    public void InsideOneArchiveSegmentsCompareAsUsual()
    {
        VfsContainer container = new(Archive);

        Assert.True(VfsPaths.IsSameOrUnder(new VfsPath("zip", "/a/b") { Container = container }, new VfsPath("zip", "/a") { Container = container }));
        Assert.False(VfsPaths.IsSameOrUnder(
            new VfsPath("zip", "/a/b") { Container = container },
            new VfsPath("zip", "/a") { Container = new VfsContainer(VfsPath.Local(Path.Join(Home, "other.zip"))) }));
        Assert.False(VfsPaths.IsSameOrUnder(new VfsPath("zip", "/a") { Container = container }, new VfsPath("zip", "/a")));
    }

    [Fact]
    public void AnArchivePathShowsWhereTheArchiveIs() =>
        Assert.Equal("file://" + Path.Join(Home, "a.zip") + "!zip:///docs", (new VfsPath("zip", "/docs") { Container = new VfsContainer(Archive) }).ToString());

    [Fact]
    public void ContainersCompareExactly()
    {
        // Equality is identity for navigation and history; only IsSameOrUnder is lenient. Archives are read-only, so
        // "into itself" through a differently cased name cannot happen.
        VfsPath upper = new("zip", "/a") { Container = new VfsContainer(VfsPath.Local(Path.Join(Home, "A.zip"))) };
        VfsPath lower = new("zip", "/a") { Container = new VfsContainer(Archive) };

        Assert.NotEqual(upper, lower);
        Assert.False(VfsPaths.IsSameOrUnder(upper, lower));
    }

    [Theory]
    [InlineData("/", "")]
    [InlineData("/docs", "/docs")]
    [InlineData("/docs/x.txt", "/docs/x.txt")]
    public void AnArchivePathIsShownAsTheArchiveFollowedByTheInnerPath(string inner, string shown)
    {
        ArgumentNullException.ThrowIfNull(shown);
        Assert.Equal(Shown(shown), VfsPaths.Display(new VfsPath("zip", inner) { Container = new VfsContainer(Archive) }));
    }

    [Fact]
    public void APlainPathIsShownAsItIs() => Assert.Equal(Home, VfsPaths.Display(VfsPath.Local(Home)));

    [Fact]
    public void ANestedArchiveIsShownThroughEveryContainer()
    {
        VfsPath inner = VfsPaths.Child(VfsPath.Inside(VfsPaths.Child(VfsPath.Inside(Archive, "zip"), "b.tar"), "tar"), "c");

        Assert.Equal(Shown("/b.tar/c"), VfsPaths.Display(inner));
    }

    [Theory]
    [InlineData("/docs", "zip", "/docs", true)]
    [InlineData("", "zip", "/", true)]
    [InlineData("per", "file", null, false)]
    public void TypingAPathInsideAnArchiveStaysInItAndAnythingElseLeaves(string typedAfterArchive, string scheme, string? path, bool inside)
    {
        ArgumentNullException.ThrowIfNull(typedAfterArchive);
        VfsPath current = new("zip", "/x") { Container = new VfsContainer(Archive) };
        string typed = Shown(typedAfterArchive);

        VfsPath result = Typed(current, typed);
        path ??= typed;   // a.zipper: a sibling on the disk, not inside a.zip

        Assert.Equal(new VfsPath(scheme, path) { Container = inside ? new VfsContainer(Archive) : null }, result);
    }

    [Fact]
    public void TypingAnotherFolderFromInsideAnArchiveLeavesIt()
    {
        string elsewhere = OperatingSystem.IsWindows() ? @"C:\etc" : "/etc";

        Assert.Equal(VfsPath.Local(elsewhere), Typed(new VfsPath("zip", "/x") { Container = new VfsContainer(Archive) }, elsewhere));
    }

    [Fact]
    public void TypingOutsideAnArchiveKeepsTheScheme() =>
        Assert.Equal(new VfsPath("sftp", "/b"), Typed(new VfsPath("sftp", "/a"), "/b"));

    private static VfsPath Typed(VfsPath current, string typed) =>
        Assert.IsType<TypedPath>(VfsPaths.FromTyped(current, typed, new AddressDefaults("me", new NoRemoteSchemes())).Value).Path;
}

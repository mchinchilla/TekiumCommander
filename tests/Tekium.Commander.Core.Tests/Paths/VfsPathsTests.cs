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

    [Fact]
    public void DifferentSchemesAreNeverUnderEachOther() =>
        Assert.False(VfsPaths.IsSameOrUnder(new VfsPath("zip", "/a/b"), new VfsPath("mem", "/a")));

    private static readonly string Home = OperatingSystem.IsWindows() ? @"C:\home\u" : "/home/u";
    private static readonly VfsPath Archive = VfsPath.Local(Path.Join(Home, "a.zip"));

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
            new VfsPath("zip", "/a") { Container = new VfsContainer(VfsPath.Local("/home/u/b.zip")) });

    [Fact]
    public void AnArchivesContentIsUnderTheFoldersAboveTheArchive()
    {
        VfsPath inner = new("zip", "/docs") { Container = new VfsContainer(Archive) };

        Assert.True(VfsPaths.IsSameOrUnder(inner, VfsPath.Local("/home/u")));
        Assert.True(VfsPaths.IsSameOrUnder(inner, VfsPath.Local("/home")));
        Assert.False(VfsPaths.IsSameOrUnder(inner, VfsPath.Local("/home/other")));
        Assert.False(VfsPaths.IsSameOrUnder(VfsPath.Local("/home/u"), inner));
    }

    [Fact]
    public void InsideOneArchiveSegmentsCompareAsUsual()
    {
        VfsContainer container = new(Archive);

        Assert.True(VfsPaths.IsSameOrUnder(new VfsPath("zip", "/a/b") { Container = container }, new VfsPath("zip", "/a") { Container = container }));
        Assert.False(VfsPaths.IsSameOrUnder(
            new VfsPath("zip", "/a/b") { Container = container },
            new VfsPath("zip", "/a") { Container = new VfsContainer(VfsPath.Local("/home/u/other.zip")) }));
        Assert.False(VfsPaths.IsSameOrUnder(new VfsPath("zip", "/a") { Container = container }, new VfsPath("zip", "/a")));
    }

    [Fact]
    public void AnArchivePathShowsWhereTheArchiveIs() =>
        Assert.Equal("file:///home/u/a.zip!zip:///docs", (new VfsPath("zip", "/docs") { Container = new VfsContainer(Archive) }).ToString());

    [Fact]
    public void ContainersCompareExactly()
    {
        // Equality is identity for navigation and history; only IsSameOrUnder is lenient. Archives are read-only, so
        // "into itself" through a differently cased name cannot happen.
        VfsPath upper = new("zip", "/a") { Container = new VfsContainer(VfsPath.Local("/home/u/A.zip")) };
        VfsPath lower = new("zip", "/a") { Container = new VfsContainer(Archive) };

        Assert.NotEqual(upper, lower);
        Assert.False(VfsPaths.IsSameOrUnder(upper, lower));
    }

    [Theory]
    [InlineData("/", "/home/u/a.zip")]
    [InlineData("/docs", "/home/u/a.zip/docs")]
    [InlineData("/docs/x.txt", "/home/u/a.zip/docs/x.txt")]
    public void AnArchivePathIsShownAsTheArchiveFollowedByTheInnerPath(string inner, string shown) =>
        Assert.Equal(shown, VfsPaths.Display(new VfsPath("zip", inner) { Container = new VfsContainer(Archive) }));

    [Fact]
    public void APlainPathIsShownAsItIs() => Assert.Equal("/home/u", VfsPaths.Display(VfsPath.Local("/home/u")));

    [Fact]
    public void ANestedArchiveIsShownThroughEveryContainer()
    {
        VfsPath inner = VfsPaths.Child(VfsPath.Inside(VfsPaths.Child(VfsPath.Inside(Archive, "zip"), "b.tar"), "tar"), "c");

        Assert.Equal("/home/u/a.zip/b.tar/c", VfsPaths.Display(inner));
    }

    [Theory]
    [InlineData("/home/u/a.zip/docs", "zip", "/docs", true)]
    [InlineData("/home/u/a.zip", "zip", "/", true)]
    [InlineData("/home/u/a.zipper", "file", "/home/u/a.zipper", false)]
    [InlineData("/etc", "file", "/etc", false)]
    public void TypingAPathInsideAnArchiveStaysInItAndAnythingElseLeaves(string typed, string scheme, string path, bool inside)
    {
        VfsPath current = new("zip", "/x") { Container = new VfsContainer(Archive) };

        VfsPath result = Typed(current, typed);

        Assert.Equal(new VfsPath(scheme, path) { Container = inside ? new VfsContainer(Archive) : null }, result);
    }

    [Fact]
    public void TypingOutsideAnArchiveKeepsTheScheme() =>
        Assert.Equal(new VfsPath("sftp", "/b"), Typed(new VfsPath("sftp", "/a"), "/b"));

    private static VfsPath Typed(VfsPath current, string typed) =>
        Assert.IsType<TypedPath>(VfsPaths.FromTyped(current, typed, new AddressDefaults("me", new NoRemoteSchemes())).Value).Path;

    private sealed class NoRemoteSchemes : IRemoteSchemes
    {
        public bool TryGetDefaultPort(string scheme, out int port)
        {
            port = 0;
            return false;
        }
    }
}

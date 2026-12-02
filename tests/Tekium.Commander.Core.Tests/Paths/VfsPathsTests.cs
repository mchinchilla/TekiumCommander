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
    [InlineData(@"\\server\share\dir", @"\\server\share\", "dir")]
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
}

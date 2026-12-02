using Tekium.Commander.Abstractions;
using Tekium.Commander.Core.Paths;
using Xunit;

namespace Tekium.Commander.Core.Tests.Paths;

public sealed class RemotePathsTests
{
    private static readonly AddressDefaults Defaults = new("me", new Schemes());

    private static VfsAuthority Authority(string user, string host, int port)
    {
        Assert.True(VfsAuthority.TryCreate(user, host, port, out VfsAuthority? authority));
        return authority;
    }

    private static VfsPath Remote(string path, string user = "ana", string host = "example.com", int port = 22) =>
        new("sftp", path) { Authority = Authority(user, host, port) };

    private static VfsPath Typed(VfsPath current, string typed) =>
        VfsPaths.FromTyped(current, typed, Defaults) switch
        {
            TypedPath path => path.Path,
            AddressRejected rejected => throw new Xunit.Sdk.XunitException($"rejected: {rejected.Problem}"),
        };

    private static AddressProblem Rejection(string typed) =>
        VfsPaths.FromTyped(VfsPath.Local("/home"), typed, Defaults) switch
        {
            AddressRejected rejected => rejected.Problem,
            TypedPath path => throw new Xunit.Sdk.XunitException($"accepted: {path.Path}"),
        };

    // ---- the authority ----

    [Fact]
    public void TheHostIsLowercasedAndTheUserIsNot() =>
        Assert.Equal(Authority("Ana", "example.com", 22), Authority("Ana", "EXAMPLE.Com", 22));

    [Fact]
    public void UsersDifferingInCaseAreDifferentAccounts() =>
        Assert.NotEqual(Authority("Ana", "h", 22), Authority("ana", "h", 22));

    [Theory]
    [InlineData("", "h", 22)]
    [InlineData("u", "", 22)]
    [InlineData("u:secret", "h", 22)]
    [InlineData("u", "h/x", 22)]
    [InlineData("u", "h x", 22)]
    [InlineData("u", "h", 0)]
    [InlineData("u", "h", 65536)]
    [InlineData("u\n", "h", 22)]
    public void InvalidPartsAreRefused(string user, string host, int port) =>
        Assert.False(VfsAuthority.TryCreate(user, host, port, out _));

    [Fact]
    public void AnIPv6HostIsShownInBrackets() => Assert.Equal("u@[::1]:22", Authority("u", "::1", 22).ToString());

    // ---- shown ----

    [Theory]
    [InlineData("/", "sftp://ana@example.com:22/")]
    [InlineData("/home/ana", "sftp://ana@example.com:22/home/ana")]
    public void ARemotePathShowsItsSchemeAndAuthority(string path, string shown) =>
        Assert.Equal(shown, VfsPaths.Display(Remote(path)));

    [Fact]
    public void AnotherVirtualSchemeShowsItsScheme() => Assert.Equal("mem:///a", VfsPaths.Display(new VfsPath("mem", "/a")));

    [Fact]
    public void AnArchiveOnAServerIsShownThroughTheServer() =>
        Assert.Equal("sftp://ana@example.com:22/x/a.zip/docs", VfsPaths.Display(new VfsPath("zip", "/docs") { Container = new VfsContainer(Remote("/x/a.zip")) }));

    [Fact]
    public void ToStringCarriesTheAuthority() => Assert.Equal("sftp://ana@example.com:22/x", Remote("/x").ToString());

    // ---- typed ----

    [Fact]
    public void TypingAnAddressNormalizesIt() =>
        Assert.Equal(Remote("/x", "Ana", "example.com", 2222), Typed(VfsPath.Local("/home"), "sftp://Ana@Example.COM:2222/x"));

    [Fact]
    public void AMissingUserAndPortAreFilledInWhenTyped() =>
        Assert.Equal(Remote("/x", "me", "example.com", 22), Typed(VfsPath.Local("/home"), "SFTP://example.com/x"));

    [Fact]
    public void AnAddressWithoutAPathIsTheRoot() =>
        Assert.Equal(Remote("/", "ana", "example.com", 22), Typed(VfsPath.Local("/home"), "sftp://ana@example.com"));

    [Fact]
    public void AnIPv6AddressIsTypedInBrackets() =>
        Assert.Equal(Remote("/", "u", "::1", 2222), Typed(VfsPath.Local("/home"), "sftp://u@[::1]:2222/"));

    [Theory]
    [InlineData("sftp://ana:secret@example.com/x")]
    [InlineData("sftp://ana:secret@[::1/x")]
    [InlineData("ftp://ana:secret@example.com/x")]
    [InlineData("sftp://ana:p@ss@example.com/x")]
    public void AnAddressWithAPasswordIsRefusedBeforeAnythingElse(string typed) =>
        Assert.Equal(AddressProblem.PasswordInAddress, Rejection(typed));

    [Fact]
    public void AUserNameMayHoldAnAtSign()
    {
        // Some hosting providers name accounts user@domain; the last @ separates the host.
        VfsPath typed = Typed(VfsPath.Local("/home"), "sftp://ana@example.org@host.example:22/x");

        Assert.Equal(Remote("/x", "ana@example.org", "host.example", 22), typed);
        Assert.Equal(typed, Typed(typed, VfsPaths.Display(typed)));
    }

    [Fact]
    public void AnAuthorityForASchemeThatIsNotRemoteIsRefused() =>
        Assert.Equal(AddressProblem.UnknownScheme, Rejection("ftp://ana@example.com/x"));

    [Theory]
    [InlineData("sftp://")]
    [InlineData("sftp:///x")]
    [InlineData("sftp://ana@/x")]
    [InlineData("sftp://example.com:0/x")]
    [InlineData("sftp://example.com:99999/x")]
    [InlineData("sftp://example.com:ab/x")]
    [InlineData("sftp://[::1/x")]
    [InlineData("sftp://a b/x")]
    public void MalformedAddressesAreRefused(string typed) => Assert.Equal(AddressProblem.Malformed, Rejection(typed));

    [Fact]
    public void ABarePathTypedOnAServerStaysOnThatServer() =>
        Assert.Equal(Remote("/etc"), Typed(Remote("/home/ana"), "/etc"));

    [Fact]
    public void AFileAddressGoesToTheLocalDisk()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix path rules.");
        Assert.Equal(VfsPath.Local("/etc"), Typed(Remote("/home/ana"), "file:///etc"));
    }

    [Fact]
    public void AVirtualSchemeWithoutAuthorityIsTypedAsShown() =>
        Assert.Equal(new VfsPath("mem", "/a"), Typed(VfsPath.Local("/home"), "mem:///a"));

    [Fact]
    public void TypingInsideAnArchiveOnAServerStaysInIt()
    {
        VfsPath archive = Remote("/x/a.zip");
        VfsPath current = new("zip", "/a") { Container = new VfsContainer(archive) };

        Assert.Equal(new VfsPath("zip", "/docs") { Container = new VfsContainer(archive) }, Typed(current, "sftp://ana@example.com:22/x/a.zip/docs"));
        Assert.Equal(Remote("/x"), Typed(current, "/x"));
    }

    /// <summary>
    /// What a location shows, typed back from anywhere, is that location. Local paths are shown bare, so from another
    /// file system they are typed with <c>file://</c> (the bar and the F5 target read text against their own folder).
    /// </summary>
    [Fact]
    public void WhatIsShownTypesBackToTheSameLocationFromAnywhere()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix path rules.");
        VfsPath local = VfsPath.Local("/home/u/docs");
        VfsPath localArchive = new("zip", "/d") { Container = new VfsContainer(VfsPath.Local("/home/u/a.zip")) };
        VfsPath remote = Remote("/srv/data");
        VfsPath otherServer = Remote("/srv/data", "bob", "other.example", 2222);
        VfsPath remoteArchive = new("zip", "/d") { Container = new VfsContainer(Remote("/x/a.zip")) };
        VfsPath memory = new("mem", "/m");
        VfsPath[] everywhere = [local, localArchive, remote, otherServer, remoteArchive, memory];

        foreach (VfsPath target in everywhere)
        {
            Assert.Equal(target, Typed(target, VfsPaths.Display(target)));
        }

        foreach (VfsPath current in everywhere)
        {
            foreach (VfsPath target in (VfsPath[])[local, remote, otherServer, memory])
            {
                string typed = target.Scheme == VfsPath.LocalScheme ? "file://" + VfsPaths.Display(target) : VfsPaths.Display(target);
                Assert.Equal(target, Typed(current, typed));
            }
        }
    }

    // ---- comparisons ----

    [Fact]
    public void TheSameFolderOnTwoServersIsNotNested()
    {
        Assert.False(VfsPaths.IsSameOrUnder(Remote("/a/b"), Remote("/a", "ana", "other.example")));
        Assert.True(VfsPaths.IsSameOrUnder(Remote("/a/b"), Remote("/a")));
        Assert.False(VfsPaths.IsSameOrUnder(Remote("/a/b"), new VfsPath("sftp", "/a")));
    }

    [Fact]
    public void OneFileSystemIsSchemeAuthorityAndContainer()
    {
        Assert.True(VfsPaths.SameFileSystem(Remote("/a"), Remote("/b")));
        Assert.False(VfsPaths.SameFileSystem(Remote("/a"), Remote("/a", port: 2222)));
        Assert.False(VfsPaths.SameFileSystem(Remote("/a"), Remote("/a", user: "bob")));
        Assert.True(VfsPaths.SameFileSystem(VfsPath.Local("/a"), VfsPath.Local("/b")));
        Assert.False(VfsPaths.SameFileSystem(VfsPath.Local("/a"), new VfsPath("zip", "/a") { Container = new VfsContainer(VfsPath.Local("/a.zip")) }));
    }

    [Fact]
    public void MovingAroundAServerKeepsTheAuthority()
    {
        VfsPath child = VfsPaths.Child(Remote("/a"), "b");
        Assert.Equal(Remote("/a/b"), child);
        Assert.True(VfsPaths.TryGetParent(child, out VfsPath parent, out _));
        Assert.Equal(Remote("/a"), parent);
        Assert.False(VfsPaths.TryGetParent(Remote("/"), out _, out _));
    }

    private sealed class Schemes : IRemoteSchemes
    {
        public bool TryGetDefaultPort(string scheme, out int port)
        {
            port = 22;
            return string.Equals(scheme, "sftp", StringComparison.OrdinalIgnoreCase);
        }
    }
}

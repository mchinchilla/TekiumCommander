using Tekium.Commander.Abstractions;
using Tekium.Commander.Core.Settings;
using Xunit;

namespace Tekium.Commander.Core.Tests.Settings;

/// <summary>The panels' tabs in settings.json (docs/adr/0041): each location as data, and a bad one costs only itself.</summary>
public sealed class TabsSettingsCodecTests
{
    private static readonly string Home = OperatingSystem.IsWindows() ? @"C:\Users\ana" : "/home/ana";

    private static readonly string Archive = OperatingSystem.IsWindows() ? @"C:\Users\ana\a.zip" : "/home/ana/a.zip";

    [Fact]
    public void NothingSavedIsNoTabs()
    {
        AppSettings read = Read("{}");

        Assert.Null(read.LeftTabs);
        Assert.Null(read.RightTabs);
    }

    [Fact]
    public void LocalArchiveAndRemoteTabsReadBack()
    {
        Assert.True(VfsAuthority.TryCreate("ana", "example.org", 2222, out VfsAuthority? server));
        var left = new SavedTabs(
            [
                VfsPath.Local(Home),
                VfsPath.Inside(VfsPath.Local(Archive), "zip") with { Path = "/docs" },
                new VfsPath("sftp", "/srv") { Authority = server },
            ],
            Current: 1);
        var right = new SavedTabs([VfsPath.Local(Home)], Current: 0);

        AppSettings read = Read(SettingsCodec.Write(AppSettings.Default with { LeftTabs = left, RightTabs = right }));

        Assert.Equal(left, read.LeftTabs);
        Assert.Equal(right, read.RightTabs);
    }

    [Fact]
    public void TheSameTabsAreEqualWhateverListHoldsThem()
    {
        var one = new SavedTabs([VfsPath.Local(Home)], 0);
        var other = new SavedTabs(new List<VfsPath> { VfsPath.Local(Home) }, 0);

        Assert.Equal(one, other);
        Assert.Equal(one.GetHashCode(), other.GetHashCode());
        Assert.NotEqual(one, other with { Current = 1 });
    }

    [Fact]
    public void ABadLocationCostsOnlyItselfAndTheCurrentTabFollowsItsEntry()
    {
        string json = $$"""
            { "tabs": { "left": { "current": 2, "locations": [
                { "scheme": "file", "path": "relative/path" },
                { "scheme": "file", "path": {{Quote(Home)}} },
                { "scheme": "file", "path": {{Quote(Archive)}} },
                { "scheme": "", "path": "/x" },
                { "scheme": "sftp", "path": "/x", "user": "ana", "host": "bad host", "port": 22 },
                { "scheme": "sftp", "path": "/x", "user": "ana", "host": "h", "port": 70000 },
                { "scheme": "zip", "path": "docs", "archive": { "scheme": "file", "path": {{Quote(Archive)}} } },
                { "scheme": "zip", "path": "/", "archive": { "scheme": "file", "path": "nowhere" } },
                42,
                { "scheme": "mem", "path": "/a" }
            ] } } }
            """;

        SavedTabs? tabs = Read(json).LeftTabs;

        Assert.NotNull(tabs);
        Assert.Equal([VfsPath.Local(Home), VfsPath.Local(Archive), new VfsPath("mem", "/a")], tabs.Locations);
        Assert.Equal(1, tabs.Current);
    }

    [Theory]
    [InlineData("7")]
    [InlineData("-1")]
    [InlineData("\"one\"")]
    public void ACurrentTabOutsideTheListIsTheFirst(string current)
    {
        SavedTabs? tabs = Read($$"""{ "tabs": { "right": { "current": {{current}}, "locations": [ { "scheme": "mem", "path": "/a" }, { "scheme": "mem", "path": "/b" } ] } } }""").RightTabs;

        Assert.Equal(0, tabs?.Current);
    }

    [Fact]
    public void ACurrentTabThatWasDroppedIsTheFirst()
    {
        SavedTabs? tabs = Read("""{ "tabs": { "left": { "current": 1, "locations": [ { "scheme": "mem", "path": "/a" }, { "scheme": "mem", "path": "x" } ] } } }""").LeftTabs;

        Assert.Equal(0, tabs?.Current);
    }

    [Theory]
    [InlineData("""{ "tabs": 3 }""")]
    [InlineData("""{ "tabs": { "left": [] } }""")]
    [InlineData("""{ "tabs": { "left": { "locations": {} } } }""")]
    [InlineData("""{ "tabs": { "left": { "locations": [ { "scheme": "mem" } ] } } }""")]
    public void TabsOfTheWrongShapeAreNoTabsAndTheRestStays(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        AppSettings read = Read(json.Insert(1, """ "showHidden": true, """));

        Assert.Null(read.LeftTabs);
        Assert.True(read.ShowHidden);
    }

    [Fact]
    public void ArchivesNestedTooDeepAreDropped()
    {
        VfsPath path = VfsPath.Local(Archive);
        for (int depth = 0; depth < TabsCodec.MaxArchiveDepth + 1; depth++)
        {
            path = VfsPath.Inside(path with { Path = path.Container is null ? path.Path : "/in.zip" }, "zip");
        }

        string json = SettingsCodec.Write(AppSettings.Default with { LeftTabs = new SavedTabs([path, VfsPath.Local(Home)], 0) });

        Assert.Equal([VfsPath.Local(Home)], Read(json).LeftTabs?.Locations);
    }

    [Fact]
    public void TabsBeyondTheLimitAreDropped()
    {
        var many = new VfsPath[TabsCodec.MaxTabsPerSide + 5];
        for (int i = 0; i < many.Length; i++)
        {
            many[i] = new VfsPath("mem", "/" + i.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        string json = SettingsCodec.Write(AppSettings.Default with { RightTabs = new SavedTabs(many, many.Length - 1) });
        SavedTabs? read = Read(json).RightTabs;

        Assert.Equal(TabsCodec.MaxTabsPerSide, read?.Locations.Count);
        Assert.Equal(0, read?.Current);
    }

    private static string Quote(string text) => System.Text.Json.JsonSerializer.Serialize(text);

    private static AppSettings Read(string json) => Assert.IsType<AppSettings>(SettingsCodec.Parse(json).Value);
}

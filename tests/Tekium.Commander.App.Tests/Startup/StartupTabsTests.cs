using Tekium.Commander.Abstractions;
using Tekium.Commander.App.Startup;
using Tekium.Commander.Core.Settings;
using Xunit;

namespace Tekium.Commander.App.Tests.Startup;

/// <summary>What the app opens with (docs/adr/0041): the first frame lists only the local disk.</summary>
public sealed class StartupTabsTests
{
    private static readonly VfsPath Home = VfsPath.Local(Listings.Under("home"));
    private static readonly VfsPath Work = VfsPath.Local(Listings.Under("work"));
    private static readonly VfsPath Gone = VfsPath.Local(Listings.Under("work", "gone", "deeper"));
    private static readonly VfsPath Zip = VfsPath.Local(Listings.Under("work", "a.zip"));

    [Fact]
    public void WithNothingSavedEachSideIsOneTabAtHome()
    {
        StartupTabs tabs = Plan(null, null, null);

        foreach (SideStart side in (ReadOnlySpan<SideStart>)[tabs.Left, tabs.Right])
        {
            Assert.Equal([Home], side.Tabs);
            Assert.Equal((0, Home, (VfsPath?)null), (side.Current, side.First, side.Resume));
        }
    }

    [Fact]
    public void AFolderOnTheCommandLineTakesTheLeftTabOnScreenAndKeepsTheOthers()
    {
        StartupTabs tabs = Plan(new SavedTabs([Home, Work], 1), null, Listings.Here);

        Assert.Equal([Home, Listings.Here], tabs.Left.Tabs);
        Assert.Equal((1, Listings.Here), (tabs.Left.Current, tabs.Left.First));
    }

    [Fact]
    public void ASavedFolderIsListedAsItIsWithoutAskingTheDiskFirst()
    {
        // A dead mount must not stall Main: a folder that is gone is found out by listing it (TabsWindowTests).
        StartupTabs tabs = Plan(new SavedTabs([Gone], 0), null, null);

        Assert.Equal((Gone, (VfsPath?)null), (tabs.Left.First, tabs.Left.Resume));
    }

    [Fact]
    public void InsideAnArchiveTheFolderHoldingItShowsUntilThePluginsAreIn()
    {
        VfsPath inside = VfsPath.Inside(Zip, "zip") with { Path = "/docs" };

        StartupTabs tabs = Plan(new SavedTabs([Home, inside], 1), null, null);

        Assert.Equal((Work, (VfsPath?)inside), (tabs.Left.First, tabs.Left.Resume));
        Assert.Equal([Home, inside], tabs.Left.Tabs);
    }

    [Fact]
    public void OnAServerHomeShowsUntilThePluginsAreIn()
    {
        Assert.True(VfsAuthority.TryCreate("ana", "example.org", 22, out VfsAuthority? server));
        var remote = new VfsPath("sftp", "/srv") { Authority = server };

        StartupTabs tabs = Plan(null, new SavedTabs([remote], 0), null);

        Assert.Equal((Home, (VfsPath?)remote), (tabs.Right.First, tabs.Right.Resume));
    }

    private static StartupTabs Plan(SavedTabs? left, SavedTabs? right, VfsPath? argument) =>
        StartupTabs.Plan(left, right, argument, Home);
}

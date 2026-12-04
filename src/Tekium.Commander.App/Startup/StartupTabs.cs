using Tekium.Commander.Abstractions;
using Tekium.Commander.Core.Paths;
using Tekium.Commander.Core.Settings;

namespace Tekium.Commander.App.Startup;

/// <summary>
/// The tabs the app opens with (docs/adr/0041): the saved ones, or one tab at <c>home</c>. A folder given on the command
/// line takes the left side's tab on screen. The first frame lists only the local disk, since plugins load after it:
/// a tab on screen inside an archive or on a server shows a local folder first and goes on once they are in.
/// </summary>
/// <param name="Left">The left side.</param>
/// <param name="Right">The right side.</param>
internal sealed record StartupTabs(SideStart Left, SideStart Right)
{
    /// <summary>One tab a side, both at <paramref name="path"/>: what the app did before tabs, and what tests use.</summary>
    public static StartupTabs Single(VfsPath path) => new(new SideStart([path], 0, path, null), new SideStart([path], 0, path, null));

    /// <param name="left">The left side's saved tabs, if any.</param>
    /// <param name="right">The right side's saved tabs, if any.</param>
    /// <param name="argument">A folder given on the command line, if any.</param>
    /// <param name="home">The user's home folder.</param>
    public static StartupTabs Plan(SavedTabs? left, SavedTabs? right, VfsPath? argument, VfsPath home)
    {
        SavedTabs leftTabs = left ?? new SavedTabs([home], 0);
        if (argument is { } given)
        {
            var locations = leftTabs.Locations.ToArray();
            locations[leftTabs.Current] = given;
            leftTabs = leftTabs with { Locations = locations };
        }

        return new StartupTabs(Side(leftTabs, home), Side(right ?? new SavedTabs([home], 0), home));
    }

    /// <summary>
    /// Asks the disk nothing: a saved folder on a dead mount would stall startup before the window. A folder that is
    /// gone is found out by listing it, and the panel goes up from there (<c>PanelViewModel.OpenNearestAsync</c>).
    /// </summary>
    private static SideStart Side(SavedTabs tabs, VfsPath home)
    {
        VfsPath shown = tabs.Locations[tabs.Current];
        VfsPath outermost = shown;
        while (outermost.Container is { } container)
        {
            outermost = container.File;
        }

        if (!IsLocal(outermost))
        {
            return new SideStart(tabs.Locations, tabs.Current, home, shown);
        }

        if (shown.Container is null)
        {
            return new SideStart(tabs.Locations, tabs.Current, shown, null);
        }

        // Inside an archive on the local disk: the folder holding it, then the archive once its plugin is in.
        VfsPath folder = VfsPaths.TryGetParent(outermost, out VfsPath parent, out _) ? parent : home;
        return new SideStart(tabs.Locations, tabs.Current, folder, shown);
    }

    private static bool IsLocal(VfsPath path) =>
        string.Equals(path.Scheme, VfsPath.LocalScheme, StringComparison.Ordinal) && path.Authority is null;
}

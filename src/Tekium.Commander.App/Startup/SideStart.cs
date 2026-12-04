using Tekium.Commander.Abstractions;

namespace Tekium.Commander.App.Startup;

/// <summary>How one side opens (docs/adr/0041).</summary>
/// <param name="Tabs">Every tab's location, in order.</param>
/// <param name="Current">The tab on screen.</param>
/// <param name="First">What the tab on screen lists for the first frame: always on the local disk.</param>
/// <param name="Resume">Where it goes once the plugins are in, when its location needs one; else null.</param>
internal sealed record SideStart(IReadOnlyList<VfsPath> Tabs, int Current, VfsPath First, VfsPath? Resume);

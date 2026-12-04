namespace Tekium.Commander.App.Viewing;

/// <summary>A presentation opened: the window to show it in is the caller's.</summary>
internal readonly record struct SlideViewerReady(SlideViewerViewModel Viewer);

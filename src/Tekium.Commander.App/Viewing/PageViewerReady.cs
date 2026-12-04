namespace Tekium.Commander.App.Viewing;

/// <summary>A viewer of pages (a PDF) is ready to be shown in its window.</summary>
/// <param name="Viewer">What the window shows.</param>
internal readonly record struct PageViewerReady(PageViewerViewModel Viewer);

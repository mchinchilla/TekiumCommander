namespace Tekium.Commander.App.Viewing;

/// <summary>A viewer of a workbook is ready to be shown in its window.</summary>
/// <param name="Viewer">What the window shows.</param>
internal readonly record struct SheetViewerReady(SheetViewerViewModel Viewer);

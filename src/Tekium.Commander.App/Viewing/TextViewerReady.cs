namespace Tekium.Commander.App.Viewing;

/// <summary>A text viewer is ready to be shown in its window.</summary>
/// <param name="Viewer">What the window shows.</param>
internal readonly record struct TextViewerReady(TextViewerViewModel Viewer);

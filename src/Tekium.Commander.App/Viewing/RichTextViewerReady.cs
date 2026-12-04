namespace Tekium.Commander.App.Viewing;

/// <summary>A viewer of formatted text (a Word document) is ready to be shown in its window.</summary>
/// <param name="Viewer">What the window shows.</param>
internal readonly record struct RichTextViewerReady(RichTextViewerViewModel Viewer);

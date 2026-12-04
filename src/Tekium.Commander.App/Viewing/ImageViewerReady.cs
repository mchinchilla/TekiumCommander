namespace Tekium.Commander.App.Viewing;

/// <summary>An image viewer is ready to be shown in its window; the image decodes meanwhile.</summary>
/// <param name="Viewer">What the window shows.</param>
internal readonly record struct ImageViewerReady(ImageViewerViewModel Viewer);

namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>
/// The file is shown as slides the app draws (docs/adr/0040): a presentation, read whole by the plugin.
/// </summary>
/// <param name="Presentation">Its slides.</param>
public readonly record struct SlideView(Presentation Presentation);

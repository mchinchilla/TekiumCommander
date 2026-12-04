namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>
/// The file is shown as formatted text the app lays out to the window's width (docs/adr/0038): a word-processing
/// document, read whole by the plugin.
/// </summary>
/// <param name="Document">Plain data: the app keeps it with nothing of the plugin's in it.</param>
public readonly record struct RichTextView(RichDocument Document);

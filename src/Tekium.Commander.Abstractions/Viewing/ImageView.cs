namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>The file is shown as an image the app decodes.</summary>
/// <param name="Document">Its description and content; the receiver disposes it.</param>
public readonly record struct ImageView(IImageDocument Document);

namespace Tekium.Commander.Core.Search;

/// <summary>The whole document was searched and the text is not in it.</summary>
/// <param name="LinesCut">
/// Whether some line was longer than <see cref="TextDocumentFinder.MaxChars"/> and so searched only that far: the text
/// may still be in what was left out.
/// </param>
internal readonly record struct TextNotFound(bool LinesCut);

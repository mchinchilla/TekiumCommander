namespace Tekium.Commander.Core.Search;

/// <summary>The text was found in a document (docs/adr/0061).</summary>
/// <param name="Line">The line, from 0.</param>
/// <param name="Start">Where in the line, in characters as read: tabs are one character.</param>
/// <param name="Length">How many characters matched.</param>
/// <param name="Text">The line as it was searched, cut to <see cref="TextDocumentFinder.MaxChars"/>.</param>
/// <param name="Wrapped">Whether the search passed the end of the file (or the start, going back) to get here.</param>
internal readonly record struct TextFindHit(int Line, int Start, int Length, string Text, bool Wrapped);

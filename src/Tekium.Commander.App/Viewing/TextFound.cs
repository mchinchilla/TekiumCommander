namespace Tekium.Commander.App.Viewing;

/// <summary>The match the text viewer shows (docs/adr/0061).</summary>
/// <param name="Line">The line, from 0.</param>
/// <param name="RawStart">Where in the line as read, tabs being one character: where the next search goes on from.</param>
/// <param name="RawLength">How many characters as read.</param>
/// <param name="Start">Where in the line as shown, tabs expanded.</param>
/// <param name="Length">How many characters as shown; 0 when the match is past what the viewer shows of the line.</param>
internal readonly record struct TextFound(int Line, int RawStart, int RawLength, int Start, int Length);

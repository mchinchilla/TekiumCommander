namespace Tekium.Commander.Plugin.DocxViewer;

/// <summary>One level of a list definition (<c>w:lvl</c>).</summary>
/// <param name="Format">How its number is written: <c>decimal</c>, <c>lowerLetter</c>, <c>bullet</c>…</param>
/// <param name="Text">The marker with <c>%1</c>…<c>%9</c> for the levels' numbers ("%1.%2.", "•").</param>
/// <param name="Start">The first number.</param>
internal readonly record struct NumberingLevel(string Format, string Text, int Start);

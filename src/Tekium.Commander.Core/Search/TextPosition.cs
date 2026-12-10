namespace Tekium.Commander.Core.Search;

/// <summary>A place in a text read by lines: the line, from 0, and the character within it.</summary>
internal readonly record struct TextPosition(int Line, int Column);

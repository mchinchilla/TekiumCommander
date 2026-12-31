namespace Tekium.Commander.Core.Search;

/// <summary>More is selected than a copy takes: nothing was copied, rather than a part that looks like all of it.</summary>
/// <param name="MaxChars">How many characters a copy takes.</param>
internal readonly record struct TextTooLong(int MaxChars);

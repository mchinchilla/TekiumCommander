namespace Tekium.Commander.Core.Search;

/// <summary>The text cannot be looked for: empty, no encoding chosen, or a regular expression that does not parse.</summary>
/// <param name="Reason">Why, in the regular expression parser's words when it is one; null when the text is empty or no encoding is chosen.</param>
internal readonly record struct ContentPatternInvalid(string? Reason);

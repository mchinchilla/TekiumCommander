namespace Tekium.Commander.Core.Search;

/// <summary>A regular expression for names that does not parse.</summary>
/// <param name="Reason">The parser's words.</param>
internal readonly record struct NamePatternInvalid(string Reason);

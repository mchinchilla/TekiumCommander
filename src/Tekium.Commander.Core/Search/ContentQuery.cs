namespace Tekium.Commander.Core.Search;

/// <summary>Text to find inside files (docs/adr/0059), as typed with its options.</summary>
/// <param name="Text">The text, or a regular expression when <paramref name="Regex"/>.</param>
/// <param name="CaseSensitive">Upper and lower case differ.</param>
/// <param name="WholeWords">Only where neither side touches a letter, digit or underscore (plain text only).</param>
/// <param name="Regex">A .NET regular expression, matched line by line.</param>
/// <param name="Encodings">The encodings the file is read in.</param>
internal readonly record struct ContentQuery(string Text, bool CaseSensitive, bool WholeWords, bool Regex, SearchEncodings Encodings);

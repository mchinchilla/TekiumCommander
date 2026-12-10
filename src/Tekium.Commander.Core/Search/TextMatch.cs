namespace Tekium.Commander.Core.Search;

/// <summary>Where a text was found within a span: the index it starts at and how many characters it takes.</summary>
internal readonly record struct TextMatch(int Start, int Length);

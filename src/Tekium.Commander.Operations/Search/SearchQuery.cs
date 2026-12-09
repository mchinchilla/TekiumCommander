using Tekium.Commander.Core.Search;

namespace Tekium.Commander.Operations.Search;

/// <summary>What a search looks for (docs/adr/0059).</summary>
/// <param name="Names">Which names are kept.</param>
/// <param name="Content">Text the files must hold; null for names only. Folders never match when there is text.</param>
/// <param name="NotContaining">Keep the files that do not hold <paramref name="Content"/> instead.</param>
/// <param name="Depth">How many levels below the start are entered: 0 the start only; negative for all.</param>
internal sealed record SearchQuery(NameMatcher Names, ContentMatcher? Content, bool NotContaining, int Depth);

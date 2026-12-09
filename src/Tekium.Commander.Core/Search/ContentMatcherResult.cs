using System.Diagnostics.CodeAnalysis;

namespace Tekium.Commander.Core.Search;

/// <summary>Whether typed text can be searched for.</summary>
[SuppressMessage(
    "Performance",
    "CA1815:Override equals and operator equals on value types",
    Justification = "C# 15 union: consumed by exhaustive pattern matching, never compared. The analyzer predates unions.")]
internal union ContentMatcherResult(ContentMatcherReady, ContentPatternInvalid);

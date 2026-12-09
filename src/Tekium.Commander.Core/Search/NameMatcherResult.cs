using System.Diagnostics.CodeAnalysis;

namespace Tekium.Commander.Core.Search;

/// <summary>Whether a typed name pattern can be used.</summary>
[SuppressMessage(
    "Performance",
    "CA1815:Override equals and operator equals on value types",
    Justification = "C# 15 union: consumed by exhaustive pattern matching, never compared. The analyzer predates unions.")]
internal union NameMatcherResult(NameMatcherReady, NamePatternInvalid);

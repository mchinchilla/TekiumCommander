using System.Diagnostics.CodeAnalysis;

namespace Tekium.Commander.Core.Localization;

/// <summary>Outcome of reading a .po file.</summary>
[SuppressMessage(
    "Performance",
    "CA1815:Override equals and operator equals on value types",
    Justification = "C# 15 union: consumed by exhaustive pattern matching, never compared. The analyzer predates unions.")]
internal union PoParseResult(PoCatalog, PoMalformed);

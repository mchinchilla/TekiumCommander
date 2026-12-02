using System.Diagnostics.CodeAnalysis;

namespace Tekium.Commander.Core.Paths;

/// <summary>What typed text means: a location, or why it is not one. Switch on it exhaustively, never with <c>_</c>.</summary>
[SuppressMessage(
    "Performance",
    "CA1815:Override equals and operator equals on value types",
    Justification = "C# 15 union: consumed by exhaustive pattern matching, never compared. The analyzer predates unions.")]
internal union TypedLocation(TypedPath, AddressRejected);

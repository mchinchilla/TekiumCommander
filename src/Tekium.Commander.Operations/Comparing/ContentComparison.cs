using System.Diagnostics.CodeAnalysis;

namespace Tekium.Commander.Operations.Comparing;

/// <summary>
/// How comparing two files by content ended (docs/adr/0062). A failure is never an answer about the content: it says
/// which file could not be read and why. Switch on it exhaustively, never with <c>_</c>.
/// </summary>
[SuppressMessage(
    "Performance",
    "CA1815:Override equals and operator equals on value types",
    Justification = "C# 15 union: consumed by exhaustive pattern matching, never compared. The analyzer predates unions.")]
internal union ContentComparison(SameContent, DifferentSize, DifferentContent, ComparisonFailed, ComparisonCancelled);

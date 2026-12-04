using System.Diagnostics.CodeAnalysis;

namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>What a <see cref="SlideElement"/> holds over its geometry. Switch on it exhaustively, never with <c>_</c>.</summary>
[SuppressMessage(
    "Performance",
    "CA1815:Override equals and operator equals on value types",
    Justification = "C# 15 union: consumed by exhaustive pattern matching, never compared. The analyzer predates unions.")]
public union SlideContent(SlideText, SlideTable, SlideObject);

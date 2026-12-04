using System.Diagnostics.CodeAnalysis;

namespace Tekium.Commander.Plugin.TextViewer;

/// <summary>What <see cref="TextSniffer"/> made of a file's head. Switch on it exhaustively, never with <c>_</c>.</summary>
[SuppressMessage(
    "Performance",
    "CA1815:Override equals and operator equals on value types",
    Justification = "C# 15 union: consumed by exhaustive pattern matching, never compared. The analyzer predates unions.")]
internal union TextGuess(NotText, LooksLikeText);

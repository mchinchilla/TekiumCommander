using System.Diagnostics.CodeAnalysis;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Abstractions.Files;

/// <summary>
/// Completing a file being created. Delayed write errors surface here, so it is not optional. Every expected I/O result is a case (CLAUDE.md invariant 3); switch on it
/// exhaustively, never with <c>_</c>.
/// </summary>
[SuppressMessage(
    "Performance",
    "CA1815:Override equals and operator equals on value types",
    Justification = "C# 15 union: consumed by exhaustive pattern matching, never compared. The analyzer predates unions.")]
public union CommitResult(Committed, NoSpace, Unavailable, Failed, Cancelled);

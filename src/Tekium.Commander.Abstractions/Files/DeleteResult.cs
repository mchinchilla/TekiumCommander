using System.Diagnostics.CodeAnalysis;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Abstractions.Files;

/// <summary>
/// Deleting one entry: a file, a link (never its target), or an empty directory. Every expected I/O result is a case (CLAUDE.md invariant 3); switch on it
/// exhaustively, never with <c>_</c>.
/// </summary>
[SuppressMessage(
    "Performance",
    "CA1815:Override equals and operator equals on value types",
    Justification = "C# 15 union: consumed by exhaustive pattern matching, never compared. The analyzer predates unions.")]
public union DeleteResult(Deleted, NotFound, NotEmpty, Denied, Locked, Unavailable, Failed, Cancelled);

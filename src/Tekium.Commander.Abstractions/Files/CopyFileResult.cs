using System.Diagnostics.CodeAnalysis;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Abstractions.Files;

/// <summary>
/// Copying one file into a new file. Never replaces: an existing target is <see cref="AlreadyExists"/>. Every expected I/O result is a case (CLAUDE.md invariant 3); switch on it
/// exhaustively, never with <c>_</c>.
/// </summary>
[SuppressMessage(
    "Performance",
    "CA1815:Override equals and operator equals on value types",
    Justification = "C# 15 union: consumed by exhaustive pattern matching, never compared. The analyzer predates unions.")]
public union CopyFileResult(Copied, AlreadyExists, NotFound, NotAFile, Denied, Locked, NoSpace, InvalidName, Unreadable, Unavailable, Failed, Cancelled);

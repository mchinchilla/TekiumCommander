using Tekium.Commander.Abstractions.Files;
using System.Diagnostics.CodeAnalysis;

namespace Tekium.Commander.Abstractions.Listing;

/// <summary>
/// Outcome of <see cref="FileSystem.IFileSystemProvider.ListAsync"/>. Every expected I/O result is a case;
/// exceptions are reserved for bugs (CLAUDE.md invariant 3). Switch on it exhaustively, never with <c>_</c>.
/// </summary>
[SuppressMessage(
    "Performance",
    "CA1815:Override equals and operator equals on value types",
    Justification = "C# 15 union: consumed by exhaustive pattern matching, never compared. The analyzer predates unions.")]
public union ListResult(Listed, Incomplete, NotFound, NotADirectory, Denied, Unreadable, Unavailable, Failed, Cancelled);

using System.Diagnostics.CodeAnalysis;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Abstractions.Files;

/// <summary>
/// Creating one directory. The parent must exist (<see cref="NotFound"/> otherwise). Every expected I/O result is a case (CLAUDE.md invariant 3); switch on it
/// exhaustively, never with <c>_</c>.
/// </summary>
[SuppressMessage(
    "Performance",
    "CA1815:Override equals and operator equals on value types",
    Justification = "C# 15 union: consumed by exhaustive pattern matching, never compared. The analyzer predates unions.")]
public union CreateDirectoryResult(DirectoryCreated, AlreadyExists, NotFound, Denied, NoSpace, InvalidName, Unavailable, Failed, Cancelled);

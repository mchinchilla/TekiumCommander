using System.Diagnostics.CodeAnalysis;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Operations;

/// <summary>Why an entry failed. Switch on it exhaustively, never with <c>_</c>.</summary>
[SuppressMessage(
    "Performance",
    "CA1815:Override equals and operator equals on value types",
    Justification = "C# 15 union: consumed by exhaustive pattern matching, never compared. The analyzer predates unions.")]
internal union ItemError(NotFound, NotAFile, NotEmpty, AlreadyExists, Denied, Locked, NoSpace, InvalidName, NotWritable, TrashUnavailable, Unreadable, Unavailable, Failed, ChangedWhilePacked);

using System.Diagnostics.CodeAnalysis;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Abstractions.Files;

/// <summary>
/// Putting a trashed entry back. <see cref="AlreadyExists"/>: something new took its place; <see cref="NotFound"/>:
/// the trash was emptied. Switch on it exhaustively, never with <c>_</c>.
/// </summary>
[SuppressMessage(
    "Performance",
    "CA1815:Override equals and operator equals on value types",
    Justification = "C# 15 union: consumed by exhaustive pattern matching, never compared. The analyzer predates unions.")]
public union RestoreResult(Restored, AlreadyExists, NotFound, Denied, Failed, Cancelled);

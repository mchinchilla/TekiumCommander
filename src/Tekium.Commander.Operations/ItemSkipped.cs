using Tekium.Commander.Abstractions;

namespace Tekium.Commander.Operations;

/// <summary>An entry left alone, and why.</summary>
/// <param name="Path">The entry.</param>
/// <param name="Reason">Why.</param>
internal readonly record struct ItemSkipped(VfsPath Path, SkipReason Reason);

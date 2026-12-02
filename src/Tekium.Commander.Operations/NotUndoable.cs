using Tekium.Commander.Abstractions;

namespace Tekium.Commander.Operations;

/// <summary>A change undo will report instead of reversing.</summary>
/// <param name="Path">The entry.</param>
/// <param name="Reason">Why.</param>
internal readonly record struct NotUndoable(VfsPath Path, NotUndoableReason Reason);

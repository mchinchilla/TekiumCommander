using Tekium.Commander.Abstractions;

namespace Tekium.Commander.Operations;

/// <summary>Recreate a source folder a move emptied and removed.</summary>
internal readonly record struct UndoRemovedDirectory(VfsPath Original);

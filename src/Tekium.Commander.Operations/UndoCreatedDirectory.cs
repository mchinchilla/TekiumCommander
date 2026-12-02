using Tekium.Commander.Abstractions;

namespace Tekium.Commander.Operations;

/// <summary>Remove a folder the operation created, if it is empty again.</summary>
internal readonly record struct UndoCreatedDirectory(VfsPath Path);

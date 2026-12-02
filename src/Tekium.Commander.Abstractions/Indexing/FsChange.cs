namespace Tekium.Commander.Abstractions.Indexing;

/// <summary>One change reported by the OS watcher.</summary>
/// <param name="Kind">What happened.</param>
/// <param name="Path">Affected path (the new one for renames).</param>
public readonly record struct FsChange(FsChangeKind Kind, VfsPath Path);

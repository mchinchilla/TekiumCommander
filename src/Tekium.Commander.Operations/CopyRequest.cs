using Tekium.Commander.Abstractions;

namespace Tekium.Commander.Operations;

/// <summary>Copy entries into a folder, keeping their names.</summary>
/// <param name="Sources">Entries to copy, files or folders.</param>
/// <param name="TargetDirectory">Folder that receives them.</param>
internal readonly record struct CopyRequest(IReadOnlyList<VfsPath> Sources, VfsPath TargetDirectory);

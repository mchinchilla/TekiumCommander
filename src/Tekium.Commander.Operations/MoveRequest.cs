using Tekium.Commander.Abstractions;

namespace Tekium.Commander.Operations;

/// <summary>Move entries into a folder, keeping their names. The source goes only once the copy is in place.</summary>
/// <param name="Sources">Entries to move, files or folders.</param>
/// <param name="TargetDirectory">Folder that receives them.</param>
internal readonly record struct MoveRequest(IReadOnlyList<VfsPath> Sources, VfsPath TargetDirectory);

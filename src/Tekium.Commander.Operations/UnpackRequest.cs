using Tekium.Commander.Abstractions;

namespace Tekium.Commander.Operations;

/// <summary>Copy what archives hold into a folder (docs/adr/0042 §2): a copy whose sources are inside archives.</summary>
/// <param name="Archives">The archive files.</param>
/// <param name="TargetDirectory">Folder that receives their content.</param>
/// <param name="FolderPerArchive">Whether each archive's content goes in a folder named after it, without its suffix.</param>
internal readonly record struct UnpackRequest(IReadOnlyList<VfsPath> Archives, VfsPath TargetDirectory, bool FolderPerArchive);

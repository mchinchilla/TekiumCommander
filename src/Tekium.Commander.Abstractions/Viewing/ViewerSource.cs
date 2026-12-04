using Tekium.Commander.Abstractions.FileSystem;

namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>The file a viewer opens. Read it through <paramref name="Provider"/>: it may be inside an archive or on a server.</summary>
/// <param name="Provider">The file system holding it.</param>
/// <param name="Path">Its path.</param>
/// <param name="Probe">What <see cref="IFileViewer.Match"/> saw.</param>
public readonly record struct ViewerSource(IFileSystemProvider Provider, VfsPath Path, ViewerProbe Probe);

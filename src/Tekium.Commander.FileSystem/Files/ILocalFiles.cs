using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;

namespace Tekium.Commander.FileSystem.Files;

/// <summary>
/// One OS's single-entry file operations for the local provider (docs/adr/0013). Blocking calls: the operations engine
/// runs on the pool. Expected failures come back as union cases built from the native error code, never as exceptions.
/// </summary>
internal interface ILocalFiles
{
    StatResult Stat(VfsPath path);

    ResolveResult Resolve(VfsPath path);

    OpenReadResult OpenRead(VfsPath path);

    CreateFileResult CreateFile(VfsPath path);

    CreateDirectoryResult CreateDirectory(VfsPath path);

    RenameResult Rename(VfsPath source, VfsPath target, RenameMode mode);

    DeleteResult Delete(VfsPath path);
}

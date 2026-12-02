using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.FileSystem.Reading;

/// <summary>Reads one directory synchronously. Never throws for expected I/O outcomes.</summary>
internal interface IDirectoryReader
{
    ListResult Read(VfsPath path, CancellationToken cancellationToken);
}

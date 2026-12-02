using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.FileSystem;

namespace Tekium.Commander.Operations.Tests;

public sealed class MemoryProviderContract : TrashProviderContract
{
    private readonly MemoryFileSystem _fs = new();

    public MemoryProviderContract() => _fs.AddDirectory("/t");

    private protected override IWritableFileSystemProvider Provider => _fs;

    private protected override VfsPath At(string relative) => _fs.Path("/t/" + relative);

    private protected override void LinkToFolder(string relative, string targetRelative) => _fs.AddLink("/t/" + relative, toDirectory: true, "/t/" + targetRelative);

    private protected override void LinkToFile(string relative, string targetRelative) => _fs.AddLink("/t/" + relative, toDirectory: false, "/t/" + targetRelative);
}

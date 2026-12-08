namespace Tekium.Commander.Testing;

/// <summary>Where <see cref="MemoryFileSystem"/> can inject a fault.</summary>
internal enum MemoryOp
{
    Stat,
    List,
    OpenRead,
    Read,
    CreateFile,
    Write,
    Commit,
    CreateDirectory,
    Rename,
    Delete,
}

namespace Tekium.Commander.Operations.Tests;

/// <summary>Where <see cref="MemoryFileSystem"/> can inject a fault.</summary>
internal enum MemoryOp
{
    Stat,
    OpenRead,
    Read,
    CreateFile,
    Write,
    Commit,
    CreateDirectory,
    Rename,
    Delete,
}

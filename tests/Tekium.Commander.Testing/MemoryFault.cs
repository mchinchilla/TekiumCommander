namespace Tekium.Commander.Testing;

/// <summary>A failure <see cref="MemoryFileSystem"/> injects in place of the real outcome.</summary>
internal enum MemoryFault
{
    Denied,
    Locked,
    NoSpace,
    InvalidName,
    Failed,
}

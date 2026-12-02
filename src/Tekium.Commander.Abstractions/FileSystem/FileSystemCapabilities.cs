namespace Tekium.Commander.Abstractions.FileSystem;

/// <summary>
/// Finer optional features a provider supports. The UI asks before offering an action instead of catching
/// <see cref="NotSupportedException"/>. Whether a provider writes, or has a trash, is not a flag: it is whether it
/// implements <see cref="IWritableFileSystemProvider"/> or <see cref="ITrashFileSystemProvider"/> (docs/adr/0013), so
/// the two can never disagree.
/// </summary>
[Flags]
public enum FileSystemCapabilities
{
    /// <summary>Nothing beyond the interfaces it implements.</summary>
    None = 0,

    /// <summary>Change attributes and timestamps.</summary>
    Attributes = 4,

    /// <summary>Create and resolve symbolic and hard links.</summary>
    Links = 8,
}

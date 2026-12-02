namespace Tekium.Commander.Abstractions.FileSystem;

/// <summary>
/// What a provider supports beyond listing. The UI asks before offering an action instead of catching
/// <see cref="NotSupportedException"/>.
/// </summary>
[Flags]
public enum FileSystemCapabilities
{
    /// <summary>Listing only.</summary>
    None = 0,

    /// <summary>Create, overwrite and delete entries.</summary>
    Write = 1,

    /// <summary>Rename and move within the same provider.</summary>
    Rename = 2,

    /// <summary>Change attributes and timestamps.</summary>
    Attributes = 4,

    /// <summary>Create and resolve symbolic and hard links.</summary>
    Links = 8,
}

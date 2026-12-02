namespace Tekium.Commander.Abstractions.Listing;

/// <summary>What a directory entry is, without following links.</summary>
public enum FileEntryKind
{
    /// <summary>Regular file.</summary>
    File = 0,

    /// <summary>Directory.</summary>
    Directory = 1,

    /// <summary>Symbolic link or reparse point. See <see cref="FileEntryAttributes.LinkToDirectory"/>.</summary>
    SymbolicLink = 2,

    /// <summary>Device, socket, pipe, or an entry whose type could not be read.</summary>
    Other = 3,
}

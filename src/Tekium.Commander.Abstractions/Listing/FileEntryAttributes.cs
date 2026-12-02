namespace Tekium.Commander.Abstractions.Listing;

/// <summary>Secondary properties of a directory entry.</summary>
[Flags]
public enum FileEntryAttributes
{
    /// <summary>No flags.</summary>
    None = 0,

    /// <summary>Hidden by OS convention (dot prefix on Unix, attribute on Windows, UF_HIDDEN on macOS).</summary>
    Hidden = 1,

    /// <summary>Not writable by its owner.</summary>
    ReadOnly = 2,

    /// <summary>System file (Windows).</summary>
    System = 4,

    /// <summary>A <see cref="FileEntryKind.SymbolicLink"/> whose target is a directory.</summary>
    LinkToDirectory = 8,
}

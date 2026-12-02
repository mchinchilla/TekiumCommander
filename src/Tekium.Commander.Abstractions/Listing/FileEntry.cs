namespace Tekium.Commander.Abstractions.Listing;

/// <summary>
/// One directory entry, 24 bytes, no references. The name is not stored here: it lives in the owning
/// <see cref="DirectoryListing"/> (see docs/adr/0006). Created only through <see cref="DirectoryListingBuilder"/>.
/// </summary>
public readonly record struct FileEntry
{
    private readonly long _size;
    private readonly long _lastWriteUtcTicks;
    private readonly int _nameOffset;
    private readonly ushort _nameLength;
    private readonly byte _kind;
    private readonly byte _attributes;

    internal FileEntry(long size, long lastWriteUtcTicks, int nameOffset, ushort nameLength, FileEntryKind kind, FileEntryAttributes attributes)
    {
        _size = size;
        _lastWriteUtcTicks = lastWriteUtcTicks;
        _nameOffset = nameOffset;
        _nameLength = nameLength;
        _kind = (byte)kind;
        _attributes = (byte)attributes;
    }

    /// <summary>Size in bytes. Zero for directories.</summary>
    public long Size => _size;

    /// <summary>Last write time, UTC ticks.</summary>
    public long LastWriteUtcTicks => _lastWriteUtcTicks;

    /// <summary>Last write time as a UTC <see cref="DateTime"/>.</summary>
    public DateTime LastWriteTimeUtc => new(_lastWriteUtcTicks, DateTimeKind.Utc);

    /// <summary>Entry type, links not followed.</summary>
    public FileEntryKind Kind => (FileEntryKind)_kind;

    /// <summary>Secondary properties.</summary>
    public FileEntryAttributes Attributes => (FileEntryAttributes)_attributes;

    /// <summary>True for directories and for links that point to one.</summary>
    public bool IsDirectory =>
        Kind == FileEntryKind.Directory
        || (Kind == FileEntryKind.SymbolicLink && (Attributes & FileEntryAttributes.LinkToDirectory) != 0);

    internal int NameOffset => _nameOffset;

    internal int NameLength => _nameLength;
}

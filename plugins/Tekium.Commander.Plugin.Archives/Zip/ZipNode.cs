using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Plugin.Archives.Zip;

/// <summary>
/// One file or folder of an archive's tree. Folders exist even when the archive only implies them ("a/b.txt").
/// Its name lives in <see cref="ZipIndex"/>'s shared buffer; its children are a contiguous range there too.
/// </summary>
internal readonly record struct ZipNode(
    int NameOffset,
    int NameLength,
    int Parent,
    FileEntryKind Kind,
    long Size,
    long CompressedSize,
    long LocalHeaderOffset,
    long LastWriteUtcTicks,
    ushort Method,
    ushort Flags,
    uint Crc,
    int? UnixMode)
{
    /// <summary>Bit 0 of the general purpose flags: the entry is encrypted.</summary>
    public bool IsEncrypted => (Flags & 1) != 0;

    public int FirstChild { get; init; }

    public int ChildCount { get; init; }
}

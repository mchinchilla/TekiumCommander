using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Plugin.Archives.Zip;

/// <summary>One central directory record, decoded; zip64 sizes and offsets already applied.</summary>
internal readonly record struct ZipRecord(
    string Name,
    ushort Flags,
    ushort Method,
    uint Crc,
    long CompressedSize,
    long Size,
    long LocalHeaderOffset,
    long LastWriteUtcTicks,
    int MadeByHost,
    uint ExternalAttributes)
{
    private const int UnixHost = 3;
    private const uint UnixTypeMask = 0xF000;
    private const uint UnixSymbolicLink = 0xA000;

    public FileEntryKind Kind =>
        MadeByHost == UnixHost && ((ExternalAttributes >> 16) & UnixTypeMask) == UnixSymbolicLink
            ? FileEntryKind.SymbolicLink
            : FileEntryKind.File;

    /// <summary>Permission bits only, from archives made on Unix: never setuid, setgid or sticky.</summary>
    public int? UnixMode =>
        MadeByHost == UnixHost && (ExternalAttributes >> 16) != 0 ? (int)((ExternalAttributes >> 16) & 0x1FF) : null;

    public ZipEntryData Data => new(CompressedSize, LocalHeaderOffset, Method, Flags, Crc);
}

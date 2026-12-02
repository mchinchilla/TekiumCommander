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
    uint ExternalAttributes);

namespace Tekium.Commander.Plugin.Archives.Zip;

/// <summary>What reading a zip entry's content needs, from its central directory record.</summary>
internal readonly record struct ZipEntryData(long CompressedSize, long LocalHeaderOffset, ushort Method, ushort Flags, uint Crc)
{
    /// <summary>Bit 0 of the general purpose flags: the entry is encrypted.</summary>
    public bool IsEncrypted => (Flags & 1) != 0;
}

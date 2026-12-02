namespace Tekium.Commander.Plugin.Archives.Tar;

/// <summary>One decoded 512-byte tar header (v7, ustar, GNU).</summary>
/// <param name="Name">The entry's name, with the ustar prefix applied.</param>
/// <param name="LinkName">A link's target.</param>
/// <param name="Type">The type flag byte.</param>
/// <param name="Size">Bytes of data after the header (for a sparse entry, the stored part).</param>
/// <param name="MtimeSeconds">Seconds since 1970, if the field is readable.</param>
/// <param name="Mode">Permission bits, if readable.</param>
/// <param name="SparseRealSize">For an old GNU sparse entry, the file's full size.</param>
internal readonly record struct TarHeader(string Name, string LinkName, byte Type, long Size, long? MtimeSeconds, int? Mode, long SparseRealSize)
{
    public const int Length = 512;

    private const int ChecksumOffset = 148;
    private const int ChecksumLength = 8;

    /// <summary>Decodes <paramref name="block"/>; refuses it unless its checksum (unsigned or signed, both exist) matches.</summary>
    public static TarHeaderStatus TryParse(ReadOnlySpan<byte> block, out TarHeader header)
    {
        header = default;
        if (!block.ContainsAnyExcept((byte)0))
        {
            return TarHeaderStatus.End;
        }

        if (!TarNumber.TryRead(block.Slice(ChecksumOffset, ChecksumLength), out long stored) || !ChecksumMatches(block, stored))
        {
            return TarHeaderStatus.Damaged;
        }

        if (!TarNumber.TryRead(block.Slice(124, 12), out long size))
        {
            return TarHeaderStatus.Damaged;   // without its size, nothing after this header can be found
        }

        string name = TarText.Decode(TarText.Field(block[..100]));
        ReadOnlySpan<byte> magic = block.Slice(257, 6);
        if (magic.SequenceEqual("ustar\0"u8) && TarText.Field(block.Slice(345, 155)) is { Length: > 0 } prefix)
        {
            name = string.Concat(TarText.Decode(prefix), "/", name);   // GNU's "ustar  " uses that space for other fields
        }

        long? mtime = TarNumber.TryRead(block.Slice(136, 12), out long seconds) ? seconds : null;
        int? mode = TarNumber.TryRead(block.Slice(100, 8), out long bits) ? (int)(bits & 0x1FF) : null;
        byte type = block[156];
        long realSize = type == (byte)'S' && TarNumber.TryRead(block.Slice(483, 12), out long real) ? real : 0;
        header = new TarHeader(name, TarText.Decode(TarText.Field(block.Slice(157, 100))), type, size, mtime, mode, realSize);
        return TarHeaderStatus.Valid;
    }

    private static bool ChecksumMatches(ReadOnlySpan<byte> block, long stored)
    {
        long unsigned = 0;
        long signed = 0;
        for (int i = 0; i < Length; i++)
        {
            bool inField = i is >= ChecksumOffset and < ChecksumOffset + ChecksumLength;
            byte b = inField ? (byte)' ' : block[i];
            unsigned += b;
            signed += (sbyte)b;
        }

        return stored == unsigned || stored == signed;
    }
}

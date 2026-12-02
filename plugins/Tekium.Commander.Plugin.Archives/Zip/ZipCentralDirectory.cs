using System.Buffers;
using System.Buffers.Binary;
using System.Text;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Plugin.Archives.Zip;

/// <summary>
/// Reads a zip's central directory (PKWARE APPNOTE 6.3): end record, zip64 end record, then every entry record.
/// Anything that does not add up is <see cref="UnreadableReason.Damaged"/>, never an exception (docs/adr/0017).
/// </summary>
internal static class ZipCentralDirectory
{
    private const uint EndSignature = 0x06054b50;
    private const uint Zip64LocatorSignature = 0x07064b50;
    private const uint Zip64EndSignature = 0x06064b50;
    private const uint EntrySignature = 0x02014b50;
    private const int EndLength = 22;
    private const int Zip64LocatorLength = 20;
    private const int Zip64EndLength = 56;
    private const int EntryLength = 46;
    private const int MaxCommentLength = ushort.MaxValue;

    /// <summary>A central directory larger than this is refused as unsupported rather than read into memory.</summary>
    private const long MaxDirectoryLength = 1L << 30;

    private const ushort Utf8Flag = 1 << 11;
    private const ushort Zip64Extra = 0x0001;
    private const ushort NtfsExtra = 0x000A;
    private const ushort ExtendedTimestampExtra = 0x5455;
    private const ushort UnicodePathExtra = 0x7075;

    private static readonly Encoding Cp437 = CodePagesEncodingProvider.Instance.GetEncoding(437)!;

    /// <param name="handle">The archive, readable at any offset.</param>
    /// <param name="root">The archive's root path, for results.</param>
    /// <param name="lastWriteUtcTicks">The archive file's own time, shown for its root.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    public static async ValueTask<ArchiveParseResult<ZipEntryData>> ReadAsync(IRandomAccessReadHandle handle, VfsPath root, long lastWriteUtcTicks, CancellationToken cancellationToken)
    {
        long length = handle.Length;
        Unreadable damaged = new(root, UnreadableReason.Damaged);
        if (length < EndLength)
        {
            return damaged;
        }

        // The end record is the last thing in the file, followed only by a comment of up to 64 KiB.
        int tailLength = (int)Math.Min(length, EndLength + MaxCommentLength + Zip64LocatorLength);
        long tailStart = length - tailLength;
        byte[] tail = ArrayPool<byte>.Shared.Rent(tailLength);
        try
        {
            ReadResult read = await ExactRead.AtAsync(handle, tailStart, tail.AsMemory(0, tailLength), cancellationToken).ConfigureAwait(false);
            if (Failure(read, damaged, tailLength) is { } failure)
            {
                return failure;
            }

            int end = FindEnd(tail.AsSpan(0, tailLength));
            if (end < 0)
            {
                return damaged;
            }

            ReadOnlySpan<byte> record = tail.AsSpan(end, EndLength);
            ushort disk = BinaryPrimitives.ReadUInt16LittleEndian(record[4..]);
            ushort directoryDisk = BinaryPrimitives.ReadUInt16LittleEndian(record[6..]);
            long directoryLength = BinaryPrimitives.ReadUInt32LittleEndian(record[12..]);
            long directoryOffset = BinaryPrimitives.ReadUInt32LittleEndian(record[16..]);
            long endPosition = tailStart + end;
            long directoryEnd = endPosition;

            bool zip64 = directoryLength == uint.MaxValue || directoryOffset == uint.MaxValue || disk == ushort.MaxValue;
            if (zip64 || (end >= Zip64LocatorLength && BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(end - Zip64LocatorLength)) == Zip64LocatorSignature))
            {
                if (end < Zip64LocatorLength || BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(end - Zip64LocatorLength)) != Zip64LocatorSignature)
                {
                    return damaged;
                }

                long zip64End = (long)BinaryPrimitives.ReadUInt64LittleEndian(tail.AsSpan(end - Zip64LocatorLength + 8));
                if (zip64End < 0 || zip64End > endPosition - Zip64LocatorLength - Zip64EndLength)
                {
                    return damaged;
                }

                byte[] buffer = new byte[Zip64EndLength];
                read = await ExactRead.AtAsync(handle, zip64End, buffer, cancellationToken).ConfigureAwait(false);
                if (Failure(read, damaged, Zip64EndLength) is { } zip64Failure)
                {
                    return zip64Failure;
                }

                if (BinaryPrimitives.ReadUInt32LittleEndian(buffer) != Zip64EndSignature)
                {
                    return damaged;
                }

                disk = (ushort)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(16)), ushort.MaxValue);
                directoryDisk = (ushort)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(20)), ushort.MaxValue);
                directoryLength = (long)BinaryPrimitives.ReadUInt64LittleEndian(buffer.AsSpan(40));
                directoryOffset = (long)BinaryPrimitives.ReadUInt64LittleEndian(buffer.AsSpan(48));
                directoryEnd = zip64End;
            }

            if (disk != 0 || directoryDisk != 0)
            {
                return new Unreadable(root, UnreadableReason.Unsupported);   // split across several files
            }

            if (directoryLength < 0 || directoryOffset < 0 || directoryLength > directoryEnd)
            {
                return damaged;
            }

            if (directoryLength > MaxDirectoryLength)
            {
                return new Unreadable(root, UnreadableReason.Unsupported);
            }

            // Data prepended to the archive (a self-extractor) shifts every offset by the same amount.
            long shift = directoryEnd - directoryLength - directoryOffset;
            if (shift < 0)
            {
                return damaged;
            }

            return await ReadEntriesAsync(handle, root, directoryEnd - directoryLength, (int)directoryLength, shift, lastWriteUtcTicks, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(tail);
        }
    }

    private static async ValueTask<ArchiveParseResult<ZipEntryData>> ReadEntriesAsync(
        IRandomAccessReadHandle handle, VfsPath root, long offset, int length, long shift, long lastWriteUtcTicks, CancellationToken cancellationToken)
    {
        Unreadable damaged = new(root, UnreadableReason.Damaged);
        byte[] directory = ArrayPool<byte>.Shared.Rent(Math.Max(length, 1));
        try
        {
            ReadResult read = await ExactRead.AtAsync(handle, offset, directory.AsMemory(0, length), cancellationToken).ConfigureAwait(false);
            if (Failure(read, damaged, length) is { } failure)
            {
                return failure;
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return new Cancelled();
            }

            var builder = new ArchiveIndexBuilder<ZipEntryData>(lastWriteUtcTicks, DuplicateRule.FirstWins);
            int position = 0;
            while (position < length)
            {
                if (!TryReadEntry(directory.AsSpan(position, length - position), shift, offset, out ZipRecord record, out int consumed))
                {
                    return damaged;
                }

                builder.Add(record.Name, record.Kind, record.Size, record.LastWriteUtcTicks, record.UnixMode, record.Data);
                position += consumed;
            }

            return new ArchiveParsed<ZipEntryData>(builder.Build(handle.Length));
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(directory);
        }
    }

    /// <param name="data">The rest of the central directory.</param>
    /// <param name="shift">Bytes prepended to the archive.</param>
    /// <param name="directoryStart">Where the central directory starts: every entry's data lies before it.</param>
    /// <param name="record">The entry.</param>
    /// <param name="consumed">Bytes the record took.</param>
    private static bool TryReadEntry(ReadOnlySpan<byte> data, long shift, long directoryStart, out ZipRecord record, out int consumed)
    {
        record = default;
        consumed = 0;
        if (data.Length < EntryLength || BinaryPrimitives.ReadUInt32LittleEndian(data) != EntrySignature)
        {
            return false;
        }

        int madeByHost = data[5];
        ushort flags = BinaryPrimitives.ReadUInt16LittleEndian(data[8..]);
        ushort method = BinaryPrimitives.ReadUInt16LittleEndian(data[10..]);
        ushort dosTime = BinaryPrimitives.ReadUInt16LittleEndian(data[12..]);
        ushort dosDate = BinaryPrimitives.ReadUInt16LittleEndian(data[14..]);
        uint crc = BinaryPrimitives.ReadUInt32LittleEndian(data[16..]);
        long compressed = BinaryPrimitives.ReadUInt32LittleEndian(data[20..]);
        long size = BinaryPrimitives.ReadUInt32LittleEndian(data[24..]);
        int nameLength = BinaryPrimitives.ReadUInt16LittleEndian(data[28..]);
        int extraLength = BinaryPrimitives.ReadUInt16LittleEndian(data[30..]);
        int commentLength = BinaryPrimitives.ReadUInt16LittleEndian(data[32..]);
        uint external = BinaryPrimitives.ReadUInt32LittleEndian(data[38..]);
        long localOffset = BinaryPrimitives.ReadUInt32LittleEndian(data[42..]);
        int total = EntryLength + nameLength + extraLength + commentLength;
        if (data.Length < total)
        {
            return false;
        }

        ReadOnlySpan<byte> rawName = data.Slice(EntryLength, nameLength);
        ReadOnlySpan<byte> extra = data.Slice(EntryLength + nameLength, extraLength);
        string name = (flags & Utf8Flag) != 0 ? Encoding.UTF8.GetString(rawName) : Cp437.GetString(rawName);
        long ticks = DosTicks(dosDate, dosTime);

        while (extra.Length >= 4)
        {
            ushort id = BinaryPrimitives.ReadUInt16LittleEndian(extra);
            int fieldLength = BinaryPrimitives.ReadUInt16LittleEndian(extra[2..]);
            if (extra.Length < 4 + fieldLength)
            {
                return false;
            }

            ReadOnlySpan<byte> field = extra.Slice(4, fieldLength);
            switch (id)
            {
                case Zip64Extra:
                    // Only the fields whose header value is all ones are here, in this order.
                    if ((size == uint.MaxValue && !TakeLong(ref field, out size))
                        || (compressed == uint.MaxValue && !TakeLong(ref field, out compressed))
                        || (localOffset == uint.MaxValue && !TakeLong(ref field, out localOffset)))
                    {
                        return false;
                    }

                    break;
                case NtfsExtra when fieldLength >= 32 && BinaryPrimitives.ReadUInt16LittleEndian(field[4..]) == 1:
                    long fileTime = BinaryPrimitives.ReadInt64LittleEndian(field[8..]);
                    if (fileTime > 0 && fileTime <= DateTime.MaxValue.ToFileTimeUtc())
                    {
                        ticks = DateTime.FromFileTimeUtc(fileTime).Ticks;
                    }

                    break;
                case ExtendedTimestampExtra when fieldLength >= 5 && (field[0] & 1) != 0:
                    ticks = DateTimeOffset.FromUnixTimeSeconds(BinaryPrimitives.ReadInt32LittleEndian(field[1..])).UtcTicks;
                    break;
                case UnicodePathExtra when fieldLength > 5 && field[0] == 1:
                    // Valid only while the header name is the one it was made for.
                    var check = new Crc32();
                    check.Append(rawName);
                    if (check.Value == BinaryPrimitives.ReadUInt32LittleEndian(field[1..]))
                    {
                        name = Encoding.UTF8.GetString(field[5..]);
                    }

                    break;
                default:
                    break;   // other extra fields: not needed to list or read
            }

            extra = extra[(4 + fieldLength)..];
        }

        // Every entry's header and data lie before the central directory. Compared by subtraction, so a hostile 64-bit
        // field cannot overflow past the check.
        if (size < 0 || compressed < 0 || localOffset < 0 || localOffset > directoryStart - shift)
        {
            return false;
        }

        localOffset += shift;
        if (compressed > directoryStart - localOffset)
        {
            return false;
        }

        record = new ZipRecord(name, flags, method, crc, compressed, size, localOffset, ticks, madeByHost, external);
        consumed = total;
        return true;
    }

    private static bool TakeLong(ref ReadOnlySpan<byte> field, out long value)
    {
        if (field.Length < 8)
        {
            value = 0;
            return false;
        }

        value = (long)BinaryPrimitives.ReadUInt64LittleEndian(field);
        field = field[8..];
        return true;
    }

    /// <summary>The last end record whose comment fits in what follows it.</summary>
    private static int FindEnd(ReadOnlySpan<byte> tail)
    {
        for (int i = tail.Length - EndLength; i >= 0; i--)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(tail[i..]) == EndSignature
                && i + EndLength + BinaryPrimitives.ReadUInt16LittleEndian(tail[(i + 20)..]) <= tail.Length)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>MS-DOS date and time, local time with two-second resolution; zero when invalid.</summary>
    private static long DosTicks(ushort date, ushort time)
    {
        int year = 1980 + (date >> 9);
        int month = (date >> 5) & 0xF;
        int day = date & 0x1F;
        int hour = time >> 11;
        int minute = (time >> 5) & 0x3F;
        int second = (time & 0x1F) * 2;
        if (month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month) || hour > 23 || minute > 59 || second > 59)
        {
            return 0;
        }

        return new DateTime(year, month, day, hour, minute, second, DateTimeKind.Local).ToUniversalTime().Ticks;
    }

    /// <summary>Null when <paramref name="read"/> filled <paramref name="expected"/> bytes.</summary>
    private static ArchiveParseResult<ZipEntryData>? Failure(ReadResult read, Unreadable damaged, int expected) => read switch
    {
        BytesRead bytes => bytes.Count == expected ? null : damaged,
        Unreadable unreadable => unreadable,
        Unavailable unavailable => unavailable,
        Failed failed => failed,
        Cancelled cancelled => cancelled,
    };
}

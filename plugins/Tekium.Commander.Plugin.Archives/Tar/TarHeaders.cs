using System.Buffers;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Plugin.Archives.Tar;

/// <summary>
/// Indexes a tar archive by walking its headers (docs/adr/0019): a tar has no directory, so every header is read, in
/// windows of 64 KB rather than one read per header. Anything that does not add up is
/// <see cref="UnreadableReason.Damaged"/>, never an exception.
/// </summary>
internal static class TarHeaders
{
    private const int Window = 64 * 1024;

    /// <summary>
    /// What is read after skipping an entry's data: likely just the next header, since a file that was not small may
    /// well be followed by another. Runs of adjacent headers grow back to <see cref="Window"/>.
    /// </summary>
    private const int AfterSkip = 4 * 1024;

    /// <summary>An exbibyte: no real entry is larger, and offsets past it still add up without overflowing.</summary>
    private const long MaxEntrySize = 1L << 60;

    /// <summary>GNU long names: far beyond any real name, small enough that a hostile one cannot exhaust memory.</summary>
    private const int MaxLongName = ArchiveEntryName.MaxLength * 4;

    /// <summary>PAX headers carry a few keys; larger is hostile, and it cannot be skipped (it may carry the size).</summary>
    private const int MaxPax = 1024 * 1024;

    /// <param name="handle">
    /// The tar. Its length may be unknown until its end is read (a compressed tar inflated as it goes, docs/adr/0042 §4):
    /// then it says <see cref="long.MaxValue"/>, a read that comes back short is its end, and it says its length after.
    /// </param>
    /// <param name="root">The archive's root, for results.</param>
    /// <param name="archiveLastWriteUtcTicks">The archive file's time, for entries without one.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <param name="archiveLength">The archive file's own length when it is not the tar's (compressed); the index keeps it.</param>
    public static async ValueTask<ArchiveParseResult<TarEntryData>> ReadAsync(
        IRandomAccessReadHandle handle,
        VfsPath root,
        long archiveLastWriteUtcTicks,
        CancellationToken cancellationToken,
        long? archiveLength = null)
    {
        Unreadable damaged = new(root, UnreadableReason.Damaged);
        var builder = new ArchiveIndexBuilder<TarEntryData>(archiveLastWriteUtcTicks, DuplicateRule.LastWins);
        long length = handle.Length;
        long dataEnd = 0;
        byte[] window = ArrayPool<byte>.Shared.Rent(Window);
        long windowStart = 0;
        int windowLength = 0;
        long position = 0;
        int headers = 0;
        var pending = new Pending();
        try
        {
            while (position < length)
            {
                if ((++headers & 1023) == 0 && cancellationToken.IsCancellationRequested)
                {
                    return new Cancelled();
                }

                if (length - position < TarHeader.Length)
                {
                    return damaged;   // a partial header
                }

                if (position < windowStart || position + TarHeader.Length > windowStart + windowLength)
                {
                    int want = (int)Math.Min(position == windowStart + windowLength ? Window : AfterSkip, length - position);
                    ReadResult read = await ExactRead.AtAsync(handle, position, window.AsMemory(0, want), cancellationToken).ConfigureAwait(false);
                    if (read.Value is BytesRead { Count: var got } && got < want && handle.Length < length)
                    {
                        // A length that was unknown: the short read found the end.
                        length = handle.Length;
                        if (position >= length)
                        {
                            break;
                        }

                        want = got;
                    }

                    if (Failure(read, damaged, want) is { } failure)
                    {
                        return failure;
                    }

                    if (length - position < TarHeader.Length)
                    {
                        return damaged;   // a partial header
                    }

                    windowStart = position;
                    windowLength = want;
                }

                TarHeaderStatus status = TarHeader.TryParse(window.AsSpan((int)(position - windowStart), TarHeader.Length), out TarHeader header);
                if (status == TarHeaderStatus.End)
                {
                    break;
                }

                if (status == TarHeaderStatus.Damaged)
                {
                    return damaged;
                }

                long dataStart = position + TarHeader.Length;
                long size = header.Type is (byte)'x' or (byte)'g' or (byte)'L' or (byte)'K' ? header.Size : pending.Pax?.Size ?? header.Size;
                // Compared by subtraction: a hostile size cannot overflow past the check. A length still unknown is
                // long.MaxValue, so a size beyond any real file is refused on its own: its end would overflow.
                if (size > length - dataStart || size > MaxEntrySize)
                {
                    return damaged;
                }

                switch (header.Type)
                {
                    case (byte)'L' or (byte)'K':
                    {
                        string? text = null;
                        if (size <= MaxLongName)
                        {
                            byte[] payload = new byte[size];
                            ReadResult read = await ExactRead.AtAsync(handle, dataStart, payload, cancellationToken).ConfigureAwait(false);
                            if (Failure(read, damaged, payload.Length) is { } failure)
                            {
                                return failure;
                            }

                            text = TarText.Decode(TarText.Field(payload));
                        }

                        // Too long: the entry it names is left out; skipping the payload keeps the archive readable.
                        if (header.Type == (byte)'L')
                        {
                            pending.Name = text;
                            pending.NameTooLong |= text is null;
                        }
                        else
                        {
                            pending.LinkName = text;
                            pending.NameTooLong |= text is null;
                        }

                        break;
                    }

                    case (byte)'x' or (byte)'g':
                    {
                        if (size > MaxPax)
                        {
                            return damaged;
                        }

                        byte[] payload = new byte[size];
                        ReadResult read = await ExactRead.AtAsync(handle, dataStart, payload, cancellationToken).ConfigureAwait(false);
                        if (Failure(read, damaged, payload.Length) is { } failure)
                        {
                            return failure;
                        }

                        // Global records are checked but not applied: they set defaults for fields this index does not keep.
                        TarPax pax = header.Type == (byte)'x' ? pending.Pax ??= new TarPax() : new TarPax();
                        if (!pax.TryAdd(payload))   // records carry their own lengths; values may hold NULs
                        {
                            return damaged;
                        }

                        break;
                    }

                    default:
                        Add(builder, header, pending, dataStart, size);
                        pending = new Pending();
                        break;
                }

                position = dataStart + ((size + TarHeader.Length - 1) & ~(long)(TarHeader.Length - 1));
                dataEnd = dataStart + size;
            }

            // Only a length learned on the way can fall short of the last entry's data: a known one was checked above.
            if (dataEnd > handle.Length)
            {
                return damaged;
            }

            return new ArchiveParsed<TarEntryData>(builder.Build(archiveLength ?? length));
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(window);
        }
    }

    private static void Add(ArchiveIndexBuilder<TarEntryData> builder, in TarHeader header, Pending pending, long dataStart, long size)
    {
        if (pending.NameTooLong)
        {
            builder.Reject();
            return;
        }

        TarPax? pax = pending.Pax;
        string name = pax?.SparseName ?? pending.Name ?? pax?.Path ?? header.Name;
        long ticks = pax?.MtimeTicks ?? (header.MtimeSeconds is { } seconds ? TarNumber.Ticks(seconds) : 0);
        switch (header.Type)
        {
            case (byte)'0' or 0 or (byte)'7':
                bool sparse = pax?.Sparse == true;
                builder.Add(name, FileEntryKind.File, sparse ? pax!.SparseSize ?? size : size, ticks, header.Mode, new TarEntryData(dataStart, sparse));
                break;
            case (byte)'S':
                builder.Add(name, FileEntryKind.File, Math.Max(header.SparseRealSize, size), ticks, header.Mode, new TarEntryData(dataStart, Unsupported: true));
                break;
            case (byte)'5':
                builder.Add(name, FileEntryKind.Directory, 0, ticks, header.Mode, default);
                break;
            case (byte)'2':
                builder.Add(name, FileEntryKind.SymbolicLink, 0, ticks, header.Mode, default);
                break;
            case (byte)'1':
                // A hard link has no data of its own: it is a second name for an earlier file, or nothing.
                if (builder.TryGetFile(pending.LinkName ?? pax?.LinkPath ?? header.LinkName, out ArchiveNode<TarEntryData>? target))
                {
                    builder.Add(name, FileEntryKind.File, target.Value.Size, ticks, header.Mode, target.Value.Data);
                }
                else
                {
                    builder.Reject();
                }

                break;
            default:
                builder.Reject();   // devices, FIFOs, volume labels, continuations, vendor types
                break;
        }
    }

    /// <summary>Null when <paramref name="read"/> filled <paramref name="expected"/> bytes.</summary>
    private static ArchiveParseResult<TarEntryData>? Failure(ReadResult read, Unreadable damaged, int expected) => read switch
    {
        BytesRead bytes => bytes.Count == expected ? null : damaged,
        Unreadable unreadable => unreadable,
        Unavailable unavailable => unavailable,
        Failed failed => failed,
        Cancelled cancelled => cancelled,
    };

    /// <summary>What GNU and PAX extension headers say about the next entry.</summary>
    private sealed class Pending
    {
        public string? Name { get; set; }

        public string? LinkName { get; set; }

        public bool NameTooLong { get; set; }

        public TarPax? Pax { get; set; }
    }
}

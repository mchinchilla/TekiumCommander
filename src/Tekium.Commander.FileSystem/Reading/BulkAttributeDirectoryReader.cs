using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.FileSystem.Interop;

namespace Tekium.Commander.FileSystem.Reading;

/// <summary>
/// macOS reader over <c>getattrlistbulk(2)</c>: names, type, size, mtime, mode and flags for a whole batch of entries
/// in one syscall, instead of one stat per entry. Measured ~110 ms for 100 000 entries against ~230 ms for the
/// enumerator (docs/adr/0006). Falls back to the portable reader on volumes that do not support it.
/// </summary>
[SupportedOSPlatform("macos")]
internal sealed class BulkAttributeDirectoryReader(IDirectoryReader fallback) : IDirectoryReader
{
    private const int BufferSize = 256 * 1024;
    private const int AttributeSetSize = 20;

    public ListResult Read(VfsPath path, CancellationToken cancellationToken)
    {
        int directory = LibC.Open(path.Path, MacAttributes.OpenReadOnly | MacAttributes.OpenDirectory | MacAttributes.OpenCloseOnExec);
        if (directory < 0)
        {
            return OpenErrors.Classify(path, Marshal.GetLastPInvokeError());
        }

        byte[] buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
        using var builder = new DirectoryListingBuilder();
        try
        {
            AttrList request = Request();
            while (true)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    return new Cancelled();
                }

                int count = LibC.GetAttrListBulk(directory, ref request, buffer, (nuint)buffer.Length, MacAttributes.OptionPackInvalidAttributes);
                if (count == 0)
                {
                    return new Listed(builder.Build(path));
                }

                if (count < 0)
                {
                    int error = Marshal.GetLastPInvokeError();
                    if (error == MacAttributes.ErrorInterrupted)
                    {
                        continue;
                    }

                    if (error == MacAttributes.ErrorNotSupported && builder.Count == 0)
                    {
                        return fallback.Read(path, cancellationToken);
                    }

                    return new Incomplete(builder.Build(path), error);
                }

                AppendBatch(buffer, count, directory, builder);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
            _ = LibC.Close(directory);
        }
    }

    private static AttrList Request() => new()
    {
        BitmapCount = MacAttributes.AttrBitMapCount,
        CommonAttributes = MacAttributes.CommonReturnedAttributes | MacAttributes.CommonError | MacAttributes.CommonName
            | MacAttributes.CommonObjectType | MacAttributes.CommonModificationTime | MacAttributes.CommonAccessMask
            | MacAttributes.CommonFlags,
        FileAttributes = MacAttributes.FileDataLength,
    };

    /// <summary>
    /// Parses one batch. Layout per entry (FSOPT_PACK_INVAL_ATTRS keeps it fixed): u32 length, attribute_set_t,
    /// then attributes in bit order with ATTR_CMN_ERROR first: error, name ref, objtype, modtime, accessmask, flags,
    /// datalength. Values are 4-byte aligned, so 8-byte fields are read unaligned.
    /// </summary>
    private static void AppendBatch(ReadOnlySpan<byte> buffer, int count, int directory, DirectoryListingBuilder builder)
    {
        int entryStart = 0;
        for (int i = 0; i < count; i++)
        {
            ReadOnlySpan<byte> entry = buffer[entryStart..];
            int length = (int)BinaryPrimitives.ReadUInt32LittleEndian(entry);
            uint returnedFile = BinaryPrimitives.ReadUInt32LittleEndian(entry[16..]);
            int p = 4 + AttributeSetSize;

            uint entryError = BinaryPrimitives.ReadUInt32LittleEndian(entry[p..]);
            p += 4;
            int nameStart = p + BinaryPrimitives.ReadInt32LittleEndian(entry[p..]);
            int nameLength = (int)BinaryPrimitives.ReadUInt32LittleEndian(entry[(p + 4)..]);
            p += 8;
            uint objectType = BinaryPrimitives.ReadUInt32LittleEndian(entry[p..]);
            p += 4;
            long seconds = BinaryPrimitives.ReadInt64LittleEndian(entry[p..]);
            long nanoseconds = BinaryPrimitives.ReadInt64LittleEndian(entry[(p + 8)..]);
            p += 16;
            uint accessMask = BinaryPrimitives.ReadUInt32LittleEndian(entry[p..]);
            p += 4;
            uint flags = BinaryPrimitives.ReadUInt32LittleEndian(entry[p..]);
            p += 4;
            long dataLength = BinaryPrimitives.ReadInt64LittleEndian(entry[p..]);

            // nameLength counts the terminating NUL, which openat needs.
            ReadOnlySpan<byte> nameWithTerminator = entry.Slice(nameStart, nameLength);
            ReadOnlySpan<byte> name = nameWithTerminator[..^1];

            FileEntryKind kind = entryError != 0 ? FileEntryKind.Other : objectType switch
            {
                MacAttributes.ObjectTypeRegular => FileEntryKind.File,
                MacAttributes.ObjectTypeDirectory => FileEntryKind.Directory,
                MacAttributes.ObjectTypeSymbolicLink => FileEntryKind.SymbolicLink,
                _ => FileEntryKind.Other,
            };

            FileEntryAttributes traits = FileEntryAttributes.None;
            if ((flags & MacAttributes.FlagHidden) != 0 || (name.Length > 0 && name[0] == (byte)'.'))
            {
                traits |= FileEntryAttributes.Hidden;
            }

            if ((accessMask & MacAttributes.OwnerWrite) == 0 || (flags & MacAttributes.FlagImmutable) != 0)
            {
                traits |= FileEntryAttributes.ReadOnly;
            }

            if (kind == FileEntryKind.SymbolicLink && PointsToDirectory(directory, nameWithTerminator))
            {
                traits |= FileEntryAttributes.LinkToDirectory;
            }

            long size = kind == FileEntryKind.File && (returnedFile & MacAttributes.FileDataLength) != 0 ? dataLength : 0;
            long ticks = DateTime.UnixEpoch.Ticks + (seconds * TimeSpan.TicksPerSecond) + (nanoseconds / TimeSpan.NanosecondsPerTick);
            builder.Add(name, kind, traits, size, ticks);

            entryStart += length;
        }
    }

    /// <summary>Follows a symbolic link by opening it as a directory. Rare path: one extra syscall per link, no allocation.</summary>
    private static bool PointsToDirectory(int directory, ReadOnlySpan<byte> nullTerminatedName)
    {
        int descriptor = LibC.OpenAt(directory, nullTerminatedName, MacAttributes.OpenReadOnly | MacAttributes.OpenDirectory | MacAttributes.OpenCloseOnExec);
        if (descriptor < 0)
        {
            return false;
        }

        _ = LibC.Close(descriptor);
        return true;
    }
}

using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Tekium.Commander.Plugin.Archives.Zip;

namespace Tekium.Commander.Plugin.Archives.Tests;

/// <summary>
/// Writes zip files byte by byte, for what ZipArchive will not produce: zip64 records on small files, CP437 names,
/// encryption flags, unknown methods, sizes and CRCs that lie.
/// </summary>
internal sealed class RawZip
{
    private readonly List<Entry> _entries = [];

    /// <summary>Write zip64 end records and zip64 extra fields, with all-ones in the classic fields.</summary>
    public bool Zip64 { get; init; }

    /// <summary>Bytes before the archive, as a self-extractor has.</summary>
    public int Prefix { get; init; }

    /// <summary>How much the end record understates the central directory's offset (a damaged or hostile archive).</summary>
    public long DirectoryOffsetUnderstatedBy { get; init; }

    public RawZip Add(
        string name,
        string content,
        bool deflate = false,
        ushort flags = 0,
        ushort? method = null,
        long? declaredSize = null,
        uint? crc = null,
        byte[]? rawName = null,
        long? centralOffset = null,
        long? centralCompressedSize = null,
        ushort dosDate = 0x21)
    {
        byte[] data = Encoding.UTF8.GetBytes(content);
        byte[] stored = deflate ? Deflate(data) : data;
        var check = new Crc32();
        check.Append(data);
        _entries.Add(new Entry(
            rawName ?? Encoding.UTF8.GetBytes(name),
            stored,
            (ushort)(flags | (rawName is null ? 1 << 11 : 0)),
            method ?? (ushort)(deflate ? 8 : 0),
            crc ?? check.Value,
            declaredSize ?? data.Length,
            centralOffset,
            centralCompressedSize,
            dosDate));
        return this;
    }

    public void WriteTo(string path)
    {
        using var output = new MemoryStream();
        output.Write(new byte[Prefix]);
        var central = new MemoryStream();
        foreach (Entry entry in _entries)
        {
            long offset = output.Position - Prefix;
            Write(output, 0x04034b50u, (ushort)45, entry.Flags, entry.Method, (ushort)0, entry.DosDate, entry.Crc,
                Small(entry.Data.Length), Small(entry.Size), (ushort)entry.Name.Length, (ushort)0);
            output.Write(entry.Name);
            output.Write(entry.Data);

            long declaredOffset = entry.CentralOffset ?? offset;
            long declaredCompressed = entry.CentralCompressedSize ?? entry.Data.Length;
            byte[] extra = Zip64 ? Zip64Extra(entry.Size, declaredCompressed, declaredOffset) : [];
            Write(central, 0x02014b50u, (ushort)0x031E, (ushort)45, entry.Flags, entry.Method, (ushort)0, entry.DosDate, entry.Crc,
                Small(declaredCompressed), Small(entry.Size), (ushort)entry.Name.Length, (ushort)extra.Length, (ushort)0,
                (ushort)0, (ushort)0, 0x81A4u << 16, Small(declaredOffset));
            central.Write(entry.Name);
            central.Write(extra);
        }

        long directoryOffset = output.Position - Prefix - DirectoryOffsetUnderstatedBy;
        output.Write(central.ToArray());
        long directoryLength = central.Length;
        if (Zip64)
        {
            long zip64End = output.Position - Prefix;
            Write(output, 0x06064b50u, 44UL, (ushort)45, (ushort)45, 0u, 0u, (ulong)_entries.Count, (ulong)_entries.Count,
                (ulong)directoryLength, (ulong)directoryOffset);
            Write(output, 0x07064b50u, 0u, (ulong)zip64End, 1u);
        }

        ushort count = Zip64 ? ushort.MaxValue : (ushort)_entries.Count;
        Write(output, 0x06054b50u, (ushort)0, (ushort)0, count, count,
            Zip64 ? uint.MaxValue : (uint)directoryLength, Zip64 ? uint.MaxValue : (uint)directoryOffset, (ushort)0);
        File.WriteAllBytes(path, output.ToArray());
    }

    private uint Small(long value) => Zip64 ? uint.MaxValue : (uint)value;

    private static byte[] Zip64Extra(long size, long compressed, long offset)
    {
        byte[] extra = new byte[4 + 24];
        BinaryPrimitives.WriteUInt16LittleEndian(extra, 0x0001);
        BinaryPrimitives.WriteUInt16LittleEndian(extra.AsSpan(2), 24);
        BinaryPrimitives.WriteInt64LittleEndian(extra.AsSpan(4), size);
        BinaryPrimitives.WriteInt64LittleEndian(extra.AsSpan(12), compressed);
        BinaryPrimitives.WriteInt64LittleEndian(extra.AsSpan(20), offset);
        return extra;
    }

    private static byte[] Deflate(byte[] data)
    {
        using var output = new MemoryStream();
        using (var deflate = new DeflateStream(output, CompressionLevel.Optimal, leaveOpen: true))
        {
            deflate.Write(data);
        }

        return output.ToArray();
    }

    private static void Write(Stream stream, params object[] fields)
    {
        Span<byte> buffer = stackalloc byte[8];
        foreach (object field in fields)
        {
            int length;
            switch (field)
            {
                case ushort value:
                    BinaryPrimitives.WriteUInt16LittleEndian(buffer, value);
                    length = 2;
                    break;
                case uint value:
                    BinaryPrimitives.WriteUInt32LittleEndian(buffer, value);
                    length = 4;
                    break;
                case ulong value:
                    BinaryPrimitives.WriteUInt64LittleEndian(buffer, value);
                    length = 8;
                    break;
                default:
                    throw new ArgumentException($"Unsupported field type {field.GetType()}.", nameof(fields));
            }

            stream.Write(buffer[..length]);
        }
    }

    private readonly record struct Entry(
        byte[] Name, byte[] Data, ushort Flags, ushort Method, uint Crc, long Size, long? CentralOffset, long? CentralCompressedSize, ushort DosDate);
}

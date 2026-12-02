using System.Globalization;
using System.Text;

namespace Tekium.Commander.Plugin.Archives.Tests;

/// <summary>
/// Writes tar archives byte by byte, for what <see cref="System.Formats.Tar.TarWriter"/> will not write: bad checksums,
/// sizes past the end, base-256 fields, sparse and hostile extension headers.
/// </summary>
internal sealed class RawTar
{
    private readonly List<byte> _bytes = [];

    /// <param name="name">The name field (up to 100 bytes).</param>
    /// <param name="content">The data after the header.</param>
    /// <param name="type">The type flag.</param>
    /// <param name="link">The link name field.</param>
    /// <param name="sizeField">The raw 12-byte size field; by default the content's length in octal.</param>
    /// <param name="mtime">Seconds since 1970.</param>
    /// <param name="prefix">The ustar prefix field.</param>
    /// <param name="checksumDelta">Added to the correct checksum, to break it.</param>
    /// <param name="signedChecksum">Writes the checksum as old tools did, summing signed bytes.</param>
    /// <param name="realSize">The old GNU sparse real size field.</param>
    public RawTar Entry(
        string name,
        byte[]? content = null,
        char type = '0',
        string link = "",
        byte[]? sizeField = null,
        long mtime = 1_700_000_000,
        string prefix = "",
        int checksumDelta = 0,
        bool signedChecksum = false,
        long realSize = 0)
    {
        content ??= [];
        byte[] header = new byte[512];
        Put(header, 0, 100, Encoding.UTF8.GetBytes(name));
        Octal(header, 100, 8, 0b110_100_100);
        Octal(header, 108, 8, 0);
        Octal(header, 116, 8, 0);
        if (sizeField is null)
        {
            Octal(header, 124, 12, content.Length);
        }
        else
        {
            Put(header, 124, 12, sizeField);
        }

        Octal(header, 136, 12, mtime);
        header[156] = (byte)type;
        Put(header, 157, 100, Encoding.UTF8.GetBytes(link));
        Put(header, 257, 6, "ustar\0"u8.ToArray());
        Put(header, 263, 2, "00"u8.ToArray());
        Put(header, 345, 155, Encoding.UTF8.GetBytes(prefix));
        if (realSize > 0)
        {
            Octal(header, 483, 12, realSize);
        }

        header.AsSpan(148, 8).Fill((byte)' ');
        long sum = 0;
        foreach (byte b in header)
        {
            sum += signedChecksum ? (sbyte)b : b;
        }

        Octal(header, 148, 7, sum + checksumDelta);
        header[155] = (byte)' ';
        _bytes.AddRange(header);
        _bytes.AddRange(content);
        _bytes.AddRange(new byte[(512 - (content.Length % 512)) % 512]);
        return this;
    }

    public RawTar Entry(string name, string content, char type = '0') => Entry(name, Encoding.UTF8.GetBytes(content), type);

    /// <summary>A PAX extended header for the next entry, from key/value pairs.</summary>
    public RawTar Pax(params (string Key, string Value)[] records)
    {
        var text = new StringBuilder();
        foreach ((string key, string value) in records)
        {
            string body = $" {key}={value}\n";
            int length = Encoding.UTF8.GetByteCount(body);
            int total = length + length.ToString(CultureInfo.InvariantCulture).Length;
            if (total.ToString(CultureInfo.InvariantCulture).Length != length.ToString(CultureInfo.InvariantCulture).Length)
            {
                total++;
            }

            text.Append(CultureInfo.InvariantCulture, $"{total}{body}");
        }

        return Entry("PaxHeader", Encoding.UTF8.GetBytes(text.ToString()), 'x');
    }

    /// <summary>The end: two zero blocks.</summary>
    public RawTar End()
    {
        _bytes.AddRange(new byte[1024]);
        return this;
    }

    public byte[] ToArray() => [.. _bytes];

    public void WriteTo(string path) => File.WriteAllBytes(path, ToArray());

    /// <summary>A base-256 size field holding <paramref name="value"/>; <paramref name="negative"/> marks it 0xFF.</summary>
    public static byte[] Base256(long value, bool negative = false)
    {
        byte[] field = new byte[12];
        field[0] = negative ? (byte)0xFF : (byte)0x80;
        for (int i = 11; i > 0 && value != 0; i--)
        {
            field[i] = (byte)value;
            value >>= 8;
        }

        return field;
    }

    private static void Put(byte[] header, int offset, int length, byte[] value) => value.AsSpan(0, Math.Min(length, value.Length)).CopyTo(header.AsSpan(offset));

    private static void Octal(byte[] header, int offset, int length, long value)
    {
        string digits = Convert.ToString(value, 8).PadLeft(length - 1, '0');
        Put(header, offset, length - 1, Encoding.ASCII.GetBytes(digits));
    }
}

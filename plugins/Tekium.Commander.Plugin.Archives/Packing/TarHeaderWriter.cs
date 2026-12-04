using System.Globalization;
using System.Text;

namespace Tekium.Commander.Plugin.Archives.Packing;

/// <summary>
/// Builds tar headers (docs/adr/0042 §3): POSIX ustar, with a PAX record before it for what ustar cannot hold (a name
/// over 100 bytes or not ASCII, a size of 8 GiB or more). What any tar since 2001 reads, and this plugin's reader too.
/// </summary>
internal static class TarHeaderWriter
{
    public const int Block = 512;

    /// <summary>The largest size an 11-digit octal field holds: 8 GiB - 1.</summary>
    private const long MaxOctalSize = 0x1_FFFF_FFFF;

    /// <summary>
    /// The blocks that introduce an entry: a PAX header and its records when needed, then the ustar header.
    /// </summary>
    /// <param name="name">The entry's path, '/'-separated; a folder's ends in '/'.</param>
    /// <param name="type">'0' for a file, '5' for a folder.</param>
    /// <param name="size">The file's length; 0 for a folder.</param>
    /// <param name="mode">Permission bits.</param>
    /// <param name="mtimeSeconds">Last write time, Unix seconds.</param>
    public static byte[] Build(string name, byte type, long size, int mode, long mtimeSeconds)
    {
        bool longName = !Ascii.IsValid(name) || Encoding.UTF8.GetByteCount(name) > 100;
        bool bigSize = size > MaxOctalSize;
        if (!longName && !bigSize)
        {
            byte[] only = new byte[Block];
            Header(only, name, type, size, mode, mtimeSeconds);
            return only;
        }

        var records = new StringBuilder();
        if (longName)
        {
            records.Append(Record("path", name));
        }

        if (bigSize)
        {
            records.Append(Record("size", size.ToString(CultureInfo.InvariantCulture)));
        }

        byte[] data = Encoding.UTF8.GetBytes(records.ToString());
        int padded = (data.Length + Block - 1) / Block * Block;
        byte[] blocks = new byte[Block + padded + Block];
        Header(blocks, "PaxHeader/" + Fallback(name, 90), (byte)'x', data.Length, 0x1A4 /* 0644 */, mtimeSeconds);
        data.CopyTo(blocks, Block);
        Header(blocks.AsSpan(Block + padded), Fallback(name, 100), type, bigSize ? 0 : size, mode, mtimeSeconds);
        return blocks;
    }

    /// <summary>"len key=value\n", where len counts the whole record, its own digits included.</summary>
    private static string Record(string key, string value)
    {
        int rest = 1 + Encoding.UTF8.GetByteCount(key) + 1 + Encoding.UTF8.GetByteCount(value) + 1;
        int length = rest + 1;
        while (length != rest + length.ToString(CultureInfo.InvariantCulture).Length)
        {
            length = rest + length.ToString(CultureInfo.InvariantCulture).Length;
        }

        return string.Create(CultureInfo.InvariantCulture, $"{length} {key}={value}\n");
    }

    /// <summary>An ASCII stand-in for a name the PAX record carries: readers that ignore PAX still get a sensible one.</summary>
    private static string Fallback(string name, int max)
    {
        var ascii = new StringBuilder(Math.Min(name.Length, max));
        foreach (char c in name)
        {
            if (ascii.Length == max)
            {
                break;
            }

            ascii.Append(c is >= ' ' and < (char)0x7F ? c : '_');
        }

        return ascii.ToString();
    }

    private static void Header(Span<byte> block, string name, byte type, long size, int mode, long mtimeSeconds)
    {
        block = block[..Block];
        block.Clear();
        Encoding.ASCII.GetBytes(name, block[..100]);
        Octal(block.Slice(100, 8), mode & 0xFFF);
        Octal(block.Slice(108, 8), 0);
        Octal(block.Slice(116, 8), 0);
        Octal(block.Slice(124, 12), size);
        Octal(block.Slice(136, 12), Math.Clamp(mtimeSeconds, 0, MaxOctalSize));
        block[156] = type;
        "ustar\0"u8.CopyTo(block[257..]);
        "00"u8.CopyTo(block[263..]);
        Octal(block.Slice(329, 8), 0);
        Octal(block.Slice(337, 8), 0);

        // The checksum is summed with its own field as spaces, then written as six digits, a NUL and a space.
        block.Slice(148, 8).Fill((byte)' ');
        int sum = 0;
        foreach (byte b in block)
        {
            sum += b;
        }

        Octal(block.Slice(148, 7), sum);
        block[155] = (byte)' ';
    }

    /// <summary>Zero-padded octal digits filling all but the field's last byte, which stays NUL.</summary>
    private static void Octal(Span<byte> field, long value)
    {
        for (int i = field.Length - 2; i >= 0; i--)
        {
            field[i] = (byte)('0' + (value & 7));
            value >>= 3;
        }

        field[^1] = 0;
    }
}

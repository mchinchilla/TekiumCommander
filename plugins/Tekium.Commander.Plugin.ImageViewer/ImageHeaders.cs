using System.Buffers.Binary;
using Tekium.Commander.Abstractions.Viewing;

namespace Tekium.Commander.Plugin.ImageViewer;

/// <summary>
/// Reads the stored size of an image from its headers, without touching pixel data (docs/adr/0036 §3). Each reader
/// says how many bytes it needs; the caller reads that far and asks again.
/// </summary>
internal static class ImageHeaders
{
    public static HeaderParse Parse(ImageEncoding encoding, ReadOnlySpan<byte> data) => encoding switch
    {
        ImageEncoding.Png => Png(data),
        ImageEncoding.Jpeg => JpegHeader.Parse(data),
        ImageEncoding.Gif => Gif(data),
        ImageEncoding.Bmp => Bmp(data),
        ImageEncoding.WebP => WebP(data),
        ImageEncoding.Ico => Ico(data),
        _ => throw new ArgumentOutOfRangeException(nameof(encoding), encoding, "Not an encoding this plugin recognizes."),
    };

    /// <summary>A size with both sides above zero; anything else is a damaged header.</summary>
    internal static HeaderParse Sized(long width, long height) =>
        width is > 0 and <= int.MaxValue && height is > 0 and <= int.MaxValue
            ? new ImageHeader((int)width, (int)height, ImageOrientation.Normal)
            : new BadHeader();

    // The signature, then the IHDR chunk, always first: its length, its name, the width, the height.
    private static HeaderParse Png(ReadOnlySpan<byte> data) =>
        data.Length < 24 ? new NeedMore(24)
        : !data[12..16].SequenceEqual("IHDR"u8) ? new BadHeader()
        : Sized(BinaryPrimitives.ReadUInt32BigEndian(data[16..]), BinaryPrimitives.ReadUInt32BigEndian(data[20..]));

    // The logical screen after the signature: what every frame is drawn into.
    private static HeaderParse Gif(ReadOnlySpan<byte> data) =>
        data.Length < 10 ? new NeedMore(10)
        : Sized(BinaryPrimitives.ReadUInt16LittleEndian(data[6..]), BinaryPrimitives.ReadUInt16LittleEndian(data[8..]));

    private static HeaderParse Bmp(ReadOnlySpan<byte> data)
    {
        if (data.Length < 26)
        {
            return new NeedMore(26);
        }

        // The oldest header (OS/2, 12 bytes) has 16-bit sides; the rest 32-bit, the height negative for top-down rows.
        if (BinaryPrimitives.ReadUInt32LittleEndian(data[14..]) == 12)
        {
            return Sized(BinaryPrimitives.ReadUInt16LittleEndian(data[18..]), BinaryPrimitives.ReadUInt16LittleEndian(data[20..]));
        }

        long height = BinaryPrimitives.ReadInt32LittleEndian(data[22..]);
        return Sized(BinaryPrimitives.ReadInt32LittleEndian(data[18..]), Math.Abs(height));
    }

    private static HeaderParse WebP(ReadOnlySpan<byte> data)
    {
        if (data.Length < 30)
        {
            return new NeedMore(30);
        }

        ReadOnlySpan<byte> chunk = data[12..16];
        if (chunk.SequenceEqual("VP8 "u8))
        {
            // Lossy: a frame tag, the start code, then 14-bit sides (the top two bits are a scale).
            return !data[23..26].SequenceEqual((ReadOnlySpan<byte>)[0x9D, 0x01, 0x2A])
                ? new BadHeader()
                : Sized(BinaryPrimitives.ReadUInt16LittleEndian(data[26..]) & 0x3FFF, BinaryPrimitives.ReadUInt16LittleEndian(data[28..]) & 0x3FFF);
        }

        if (chunk.SequenceEqual("VP8L"u8))
        {
            // Lossless: a signature byte, then the sides minus one in 14 bits each.
            if (data[20] != 0x2F)
            {
                return new BadHeader();
            }

            uint bits = BinaryPrimitives.ReadUInt32LittleEndian(data[21..]);
            return Sized((bits & 0x3FFF) + 1, ((bits >> 14) & 0x3FFF) + 1);
        }

        if (chunk.SequenceEqual("VP8X"u8))
        {
            // Extended: flags, then the canvas sides minus one in 24 bits each.
            int width = data[24] | (data[25] << 8) | (data[26] << 16);
            int height = data[27] | (data[28] << 8) | (data[29] << 16);
            return Sized(width + 1L, height + 1L);
        }

        return new BadHeader();
    }

    /// <summary>How far an icon's embedded PNG may start for its own header to be read; past it, 256 is taken.</summary>
    internal const int MaxIconPngOffset = 1024 * 1024 - 24;

    // The largest image in the directory: the one the decoder shows. A side of 0 means "256 or more": an entry that
    // holds a PNG then has its true size in the PNG's own header (macOS icons carry 512 and 1024).
    private static HeaderParse Ico(ReadOnlySpan<byte> data)
    {
        if (data.Length < 6)
        {
            return new NeedMore(6);
        }

        int count = BinaryPrimitives.ReadUInt16LittleEndian(data[4..]);
        int needed = 6 + (16 * count);
        if (data.Length < needed)
        {
            return new NeedMore(needed);
        }

        int bestWidth = 0;
        int bestHeight = 0;
        for (int i = 0; i < count; i++)
        {
            ReadOnlySpan<byte> entry = data.Slice(6 + (16 * i), 16);
            int width = entry[0] == 0 ? 256 : entry[0];
            int height = entry[1] == 0 ? 256 : entry[1];
            uint offset = BinaryPrimitives.ReadUInt32LittleEndian(entry[12..]);
            if ((entry[0] == 0 || entry[1] == 0) && offset <= MaxIconPngOffset)
            {
                int end = (int)offset + 24;
                if (data.Length < end)
                {
                    return new NeedMore(end);
                }

                if (Png(data[(int)offset..end]).Value is ImageHeader embedded)
                {
                    (width, height) = (embedded.Width, embedded.Height);
                }
            }

            if ((long)width * height > (long)bestWidth * bestHeight)
            {
                (bestWidth, bestHeight) = (width, height);
            }
        }

        return Sized(bestWidth, bestHeight);
    }
}

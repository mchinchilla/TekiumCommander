using System.Buffers.Binary;
using Tekium.Commander.Abstractions.Viewing;

namespace Tekium.Commander.Plugin.Ooxml;

/// <summary>
/// A picture's encoding and size in pixels, from its signature and header, without decoding it: the app refuses a
/// picture too large to decode before trying (docs/adr/0036 §4, 0038 §4, 0040 §3).
/// </summary>
/// <param name="Encoding">One the app decodes; null for the rest (EMF, WMF, TIFF, SVG), or a header that cannot be read.</param>
/// <param name="Width">Width in pixels as stored.</param>
/// <param name="Height">Height in pixels as stored.</param>
internal readonly record struct PictureHeader(ImageEncoding? Encoding, int Width, int Height)
{
    private static ReadOnlySpan<byte> PngSignature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>Reads the header; a known signature with a header that makes no sense is no encoding at all.</summary>
    public static PictureHeader Read(ReadOnlySpan<byte> content)
    {
        PictureHeader header = Sniff(content);
        return header.Width > 0 && header.Height > 0 ? header : default;
    }

    private static PictureHeader Sniff(ReadOnlySpan<byte> content)
    {
        if (content.StartsWith(PngSignature) && content.Length >= 24)
        {
            return new(ImageEncoding.Png, BinaryPrimitives.ReadInt32BigEndian(content[16..]), BinaryPrimitives.ReadInt32BigEndian(content[20..]));
        }

        if ((content.StartsWith("GIF87a"u8) || content.StartsWith("GIF89a"u8)) && content.Length >= 10)
        {
            return new(ImageEncoding.Gif, BinaryPrimitives.ReadUInt16LittleEndian(content[6..]), BinaryPrimitives.ReadUInt16LittleEndian(content[8..]));
        }

        if (content.StartsWith("BM"u8) && content.Length >= 26)
        {
            return new(ImageEncoding.Bmp, BinaryPrimitives.ReadInt32LittleEndian(content[18..]), Math.Abs(BinaryPrimitives.ReadInt32LittleEndian(content[22..])));
        }

        if (content.Length >= 30 && content.StartsWith("RIFF"u8) && content[8..12].SequenceEqual("WEBP"u8))
        {
            return WebP(content);
        }

        if (content.Length >= 4 && content[0] == 0xFF && content[1] == 0xD8 && content[2] == 0xFF)
        {
            return Jpeg(content);
        }

        return default;
    }

    private static PictureHeader WebP(ReadOnlySpan<byte> content)
    {
        ReadOnlySpan<byte> chunk = content[12..16];
        if (chunk.SequenceEqual("VP8 "u8))
        {
            return new(ImageEncoding.WebP, BinaryPrimitives.ReadUInt16LittleEndian(content[26..]) & 0x3FFF, BinaryPrimitives.ReadUInt16LittleEndian(content[28..]) & 0x3FFF);
        }

        if (chunk.SequenceEqual("VP8L"u8))
        {
            uint bits = BinaryPrimitives.ReadUInt32LittleEndian(content[21..]);
            return new(ImageEncoding.WebP, (int)(bits & 0x3FFF) + 1, (int)((bits >> 14) & 0x3FFF) + 1);
        }

        if (chunk.SequenceEqual("VP8X"u8))
        {
            int width = content[24] | (content[25] << 8) | (content[26] << 16);
            int height = content[27] | (content[28] << 8) | (content[29] << 16);
            return new(ImageEncoding.WebP, width + 1, height + 1);
        }

        return default;
    }

    /// <summary>The size from the first start-of-frame marker, walking the segments before it.</summary>
    private static PictureHeader Jpeg(ReadOnlySpan<byte> content)
    {
        int at = 2;
        while (at + 9 < content.Length)
        {
            if (content[at] != 0xFF)
            {
                at++;
                continue;
            }

            byte marker = content[at + 1];
            if (marker is 0xFF)
            {
                at++;   // fill byte
                continue;
            }

            if (marker is 0x01 or (>= 0xD0 and <= 0xD8))
            {
                at += 2;   // markers without a length
                continue;
            }

            if (marker is >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC))
            {
                return new(ImageEncoding.Jpeg, BinaryPrimitives.ReadUInt16BigEndian(content[(at + 7)..]), BinaryPrimitives.ReadUInt16BigEndian(content[(at + 5)..]));
            }

            at += 2 + BinaryPrimitives.ReadUInt16BigEndian(content[(at + 2)..]);
        }

        return default;
    }
}

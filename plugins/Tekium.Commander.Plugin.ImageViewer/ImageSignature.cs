using System.Buffers.Binary;
using Tekium.Commander.Abstractions.Viewing;

namespace Tekium.Commander.Plugin.ImageViewer;

/// <summary>Recognizes the formats the app decodes by their first bytes, never by name (docs/adr/0036 §2).</summary>
internal static class ImageSignature
{
    /// <summary>Whether <paramref name="head"/> starts like one of the formats.</summary>
    public static bool TryRecognize(ReadOnlySpan<byte> head, out ImageEncoding encoding)
    {
        if (head.StartsWith((ReadOnlySpan<byte>)[0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]))
        {
            encoding = ImageEncoding.Png;
            return true;
        }

        if (head.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]))
        {
            encoding = ImageEncoding.Jpeg;
            return true;
        }

        if (head.StartsWith("GIF87a"u8) || head.StartsWith("GIF89a"u8))
        {
            encoding = ImageEncoding.Gif;
            return true;
        }

        // "BM" alone starts many files; the size of the header after it narrows it to bitmaps.
        if (head.Length >= 18 && head.StartsWith("BM"u8)
            && BinaryPrimitives.ReadUInt32LittleEndian(head[14..]) is 12 or 40 or 52 or 56 or 108 or 124)
        {
            encoding = ImageEncoding.Bmp;
            return true;
        }

        if (head.Length >= 12 && head.StartsWith("RIFF"u8) && head[8..12].SequenceEqual("WEBP"u8))
        {
            encoding = ImageEncoding.WebP;
            return true;
        }

        // An icon: reserved zero, type 1, a sane count, and a first entry whose reserved byte is zero.
        if (head.Length >= 22 && head.StartsWith((ReadOnlySpan<byte>)[0, 0, 1, 0])
            && BinaryPrimitives.ReadUInt16LittleEndian(head[4..]) is >= 1 and <= 255
            && head[9] == 0)
        {
            encoding = ImageEncoding.Ico;
            return true;
        }

        encoding = default;
        return false;
    }
}

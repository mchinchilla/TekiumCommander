using System.Buffers.Binary;
using Tekium.Commander.Abstractions.Viewing;

namespace Tekium.Commander.Plugin.ImageViewer;

/// <summary>
/// The Orientation tag (0x0112) from an APP1 segment, read from the first directory of its TIFF structure. A camera
/// stores the pixels as the sensor read them and says here how to turn them.
/// </summary>
internal static class ExifOrientation
{
    private const ushort OrientationTag = 0x0112;
    private const ushort ShortType = 3;

    /// <summary>The orientation in <paramref name="segment"/>, or <paramref name="otherwise"/> if it holds none.</summary>
    /// <param name="segment">The APP1 payload, after its length.</param>
    /// <param name="otherwise">What to answer when there is no readable tag: an APP1 can be XMP instead.</param>
    public static ImageOrientation Read(ReadOnlySpan<byte> segment, ImageOrientation otherwise)
    {
        if (segment.Length < 14 || !segment.StartsWith("Exif\0\0"u8))
        {
            return otherwise;
        }

        ReadOnlySpan<byte> tiff = segment[6..];
        bool little;
        if (tiff.StartsWith("II"u8))
        {
            little = true;
        }
        else if (tiff.StartsWith("MM"u8))
        {
            little = false;
        }
        else
        {
            return otherwise;
        }

        long directory = UInt32(tiff[4..], little);
        if (directory + 2 > tiff.Length)
        {
            return otherwise;
        }

        int entries = UInt16(tiff[(int)directory..], little);
        for (int i = 0; i < entries; i++)
        {
            long entry = directory + 2 + (12L * i);
            if (entry + 12 > tiff.Length)
            {
                return otherwise;
            }

            ReadOnlySpan<byte> field = tiff.Slice((int)entry, 12);
            if (UInt16(field, little) == OrientationTag)
            {
                // A SHORT value sits in the first two bytes of the value field.
                int value = UInt16(field[8..], little);
                return UInt16(field[2..], little) == ShortType && value is >= 1 and <= 8 ? (ImageOrientation)value : otherwise;
            }
        }

        return otherwise;
    }

    private static ushort UInt16(ReadOnlySpan<byte> span, bool little) =>
        little ? BinaryPrimitives.ReadUInt16LittleEndian(span) : BinaryPrimitives.ReadUInt16BigEndian(span);

    private static uint UInt32(ReadOnlySpan<byte> span, bool little) =>
        little ? BinaryPrimitives.ReadUInt32LittleEndian(span) : BinaryPrimitives.ReadUInt32BigEndian(span);
}

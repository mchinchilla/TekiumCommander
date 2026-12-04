using System.Buffers.Binary;
using Tekium.Commander.Abstractions.Viewing;

namespace Tekium.Commander.Plugin.ImageViewer;

/// <summary>
/// The size of a JPEG from its frame header, and its EXIF orientation (docs/adr/0036 §3). Walks the segments by their
/// lengths, never by searching for a marker: an EXIF thumbnail holds a whole JPEG, frame header included.
/// </summary>
internal static class JpegHeader
{
    public static HeaderParse Parse(ReadOnlySpan<byte> data)
    {
        ImageOrientation orientation = ImageOrientation.Normal;
        int position = 2;   // past the start-of-image marker
        while (true)
        {
            // A marker is 0xFF, any number of 0xFF fill bytes, then its code.
            if (data.Length < position + 2)
            {
                return new NeedMore(position + 2);
            }

            if (data[position] != 0xFF)
            {
                return new BadHeader();
            }

            byte marker = data[position + 1];
            if (marker == 0xFF)
            {
                position++;
                continue;
            }

            // Markers without a length: restart markers and the temporary one.
            if (marker is 0x01 or (>= 0xD0 and <= 0xD7))
            {
                position += 2;
                continue;
            }

            // Data starts, or the image ends, before any frame header.
            if (marker is 0xDA or 0xD9)
            {
                return new BadHeader();
            }

            if (data.Length < position + 4)
            {
                return new NeedMore(position + 4);
            }

            int length = BinaryPrimitives.ReadUInt16BigEndian(data[(position + 2)..]);
            if (length < 2)
            {
                return new BadHeader();
            }

            int end = position + 2 + length;

            // A frame header: every SOFn but DHT (C4), JPG (C8) and DAC (CC), which share the range.
            if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
            {
                if (data.Length < position + 9)
                {
                    return new NeedMore(position + 9);
                }

                int height = BinaryPrimitives.ReadUInt16BigEndian(data[(position + 5)..]);
                int width = BinaryPrimitives.ReadUInt16BigEndian(data[(position + 7)..]);
                return ImageHeaders.Sized(width, height).Value is ImageHeader header
                    ? header with { Orientation = orientation }
                    : new BadHeader();
            }

            if (marker == 0xE1)
            {
                if (data.Length < end)
                {
                    return new NeedMore(end);
                }

                orientation = ExifOrientation.Read(data[(position + 4)..end], orientation);
            }

            position = end;
        }
    }
}

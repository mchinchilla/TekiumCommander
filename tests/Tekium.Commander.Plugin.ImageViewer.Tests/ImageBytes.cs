using System.Buffers.Binary;

namespace Tekium.Commander.Plugin.ImageViewer.Tests;

/// <summary>The first bytes of images of each format, built by hand: the plugin reads headers only.</summary>
internal static class ImageBytes
{
    public static byte[] Png(uint width, uint height)
    {
        byte[] data = new byte[64];
        new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A }.CopyTo(data, 0);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(8), 13);
        "IHDR"u8.CopyTo(data.AsSpan(12));
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(16), width);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(20), height);
        return data;
    }

    public static byte[] Gif(ushort width, ushort height)
    {
        byte[] data = new byte[32];
        "GIF89a"u8.CopyTo(data);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(6), width);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(8), height);
        return data;
    }

    public static byte[] Bmp(int width, int height, uint dibSize = 40)
    {
        byte[] data = new byte[64];
        "BM"u8.CopyTo(data);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(14), dibSize);
        if (dibSize == 12)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(18), (ushort)width);
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(20), (ushort)height);
        }
        else
        {
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(18), width);
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(22), height);
        }

        return data;
    }

    public static byte[] WebP(string chunk, int width, int height)
    {
        byte[] data = new byte[40];
        "RIFF"u8.CopyTo(data);
        "WEBP"u8.CopyTo(data.AsSpan(8));
        System.Text.Encoding.ASCII.GetBytes(chunk).CopyTo(data, 12);
        switch (chunk)
        {
            case "VP8 ":
                new byte[] { 0x9D, 0x01, 0x2A }.CopyTo(data, 23);
                BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(26), (ushort)width);
                BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(28), (ushort)height);
                break;
            case "VP8L":
                data[20] = 0x2F;
                BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(21), (uint)(width - 1) | ((uint)(height - 1) << 14));
                break;
            case "VP8X":
                Int24(data.AsSpan(24), width - 1);
                Int24(data.AsSpan(27), height - 1);
                break;
        }

        return data;
    }

    public static byte[] Ico(params (byte Width, byte Height)[] entries)
    {
        byte[] data = new byte[6 + (16 * entries.Length) + 8];
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(2), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(4), (ushort)entries.Length);
        for (int i = 0; i < entries.Length; i++)
        {
            data[6 + (16 * i)] = entries[i].Width;
            data[7 + (16 * i)] = entries[i].Height;
            data[10 + (16 * i)] = 1;
        }

        return data;
    }

    /// <summary>An icon whose one entry says 0 × 0 (256 or more) and holds a PNG with its true size.</summary>
    public static byte[] IcoWithPng(uint width, uint height)
    {
        byte[] png = Png(width, height);
        byte[] data = new byte[6 + 16 + png.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(2), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(4), 1);
        data[10] = 1;
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(14), (uint)png.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(18), 22);
        png.CopyTo(data, 22);
        return data;
    }

    /// <summary>A JPEG of the given segments, then a frame header, then some scan data.</summary>
    public static byte[] Jpeg(ushort width, ushort height, params byte[][] segments)
    {
        var data = new List<byte> { 0xFF, 0xD8 };
        foreach (byte[] segment in segments)
        {
            data.AddRange(segment);
        }

        data.AddRange(Segment(0xC0, [8, (byte)(height >> 8), (byte)height, (byte)(width >> 8), (byte)width, 3, 1, 0x22, 0, 2, 0x11, 1, 3, 0x11, 1]));
        data.AddRange(Segment(0xDA, [1, 1, 0, 0, 63, 0]));
        data.AddRange([0x12, 0x34, 0x56, 0xFF, 0xD9]);
        return [.. data];
    }

    public static byte[] Segment(byte marker, byte[] payload)
    {
        byte[] segment = new byte[4 + payload.Length];
        segment[0] = 0xFF;
        segment[1] = marker;
        BinaryPrimitives.WriteUInt16BigEndian(segment.AsSpan(2), (ushort)(payload.Length + 2));
        payload.CopyTo(segment, 4);
        return segment;
    }

    /// <summary>An APP1 EXIF segment with one Orientation entry, in either byte order.</summary>
    public static byte[] Exif(ushort orientation, bool littleEndian, byte[]? trailing = null)
    {
        byte[] tiff = new byte[8 + 2 + 12 + 4];
        bool le = littleEndian;
        (le ? "II"u8 : "MM"u8).CopyTo(tiff);
        U16(tiff.AsSpan(2), 42, le);
        U32(tiff.AsSpan(4), 8, le);
        U16(tiff.AsSpan(8), 1, le);
        U16(tiff.AsSpan(10), 0x0112, le);
        U16(tiff.AsSpan(12), 3, le);
        U32(tiff.AsSpan(14), 1, le);
        U16(tiff.AsSpan(18), orientation, le);
        return Segment(0xE1, [.. "Exif\0\0"u8, .. tiff, .. trailing ?? []]);
    }

    private static void Int24(Span<byte> span, int value)
    {
        span[0] = (byte)value;
        span[1] = (byte)(value >> 8);
        span[2] = (byte)(value >> 16);
    }

    private static void U16(Span<byte> span, ushort value, bool le)
    {
        if (le)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(span, value);
        }
        else
        {
            BinaryPrimitives.WriteUInt16BigEndian(span, value);
        }
    }

    private static void U32(Span<byte> span, uint value, bool le)
    {
        if (le)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(span, value);
        }
        else
        {
            BinaryPrimitives.WriteUInt32BigEndian(span, value);
        }
    }
}

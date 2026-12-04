using System.Text.Unicode;

namespace Tekium.Commander.Plugin.TextViewer;

/// <summary>
/// Decides from a file's first bytes whether it is text, and in which encoding (docs/adr/0035 §4). The content decides;
/// the name never does. No allocation: it runs for every file the user views.
/// </summary>
internal static class TextSniffer
{
    /// <summary>More control bytes than this, per thousand, and it is not text.</summary>
    private const int MaxControlPerMille = 50;

    /// <summary>Decides on <paramref name="head"/>.</summary>
    /// <param name="head">The file's first bytes.</param>
    /// <param name="isWholeFile">Whether <paramref name="head"/> is the whole file, so a sequence cut at its end is an error.</param>
    public static TextGuess Sniff(ReadOnlySpan<byte> head, bool isWholeFile)
    {
        if (ByteOrderMark(head) is { } marked)
        {
            return new LooksLikeText(marked);
        }

        if (head.IsEmpty)
        {
            return new LooksLikeText(new TextFormat(TextEncodingKind.Utf8, 0));
        }

        if (HasBinarySignature(head))
        {
            return new NotText();
        }

        if (Utf16WithoutMark(head) is { } wide)
        {
            return new LooksLikeText(wide);
        }

        if (head.Contains((byte)0))
        {
            return new NotText();
        }

        if (Utf8.IsValid(isWholeFile ? head : WithoutCutSequence(head)))
        {
            return ControlPerMille(head, legacy: false) <= MaxControlPerMille
                ? new LooksLikeText(new TextFormat(TextEncodingKind.Utf8, 0))
                : new NotText();
        }

        return ControlPerMille(head, legacy: true) <= MaxControlPerMille
            ? new LooksLikeText(new TextFormat(TextEncodingKind.Windows1252, 0))
            : new NotText();
    }

    private static TextFormat? ByteOrderMark(ReadOnlySpan<byte> head)
    {
        if (head.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]))
        {
            return new TextFormat(TextEncodingKind.Utf8, 3);
        }

        // UTF-32LE before UTF-16LE: its mark starts with UTF-16LE's.
        if (head.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE, 0x00, 0x00]))
        {
            return new TextFormat(TextEncodingKind.Utf32LittleEndian, 4);
        }

        if (head.StartsWith((ReadOnlySpan<byte>)[0x00, 0x00, 0xFE, 0xFF]))
        {
            return new TextFormat(TextEncodingKind.Utf32BigEndian, 4);
        }

        if (head.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]))
        {
            return new TextFormat(TextEncodingKind.Utf16LittleEndian, 2);
        }

        return head.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF]) ? new TextFormat(TextEncodingKind.Utf16BigEndian, 2) : null;
    }

    /// <summary>
    /// Formats whose head may look like text, or whose bytes would pass for Windows-1252: the signature settles it before
    /// any statistics do. Formats full of zero bytes need no entry; the zero byte rule rejects them.
    /// </summary>
    private static bool HasBinarySignature(ReadOnlySpan<byte> head) =>
        head.StartsWith("%PDF-"u8)
        || head.StartsWith("PK\u0003\u0004"u8) || head.StartsWith("PK\u0005\u0006"u8) || head.StartsWith("PK\u0007\u0008"u8)  // zip, and with it docx, xlsx, odt, jar, epub
        || head.StartsWith((ReadOnlySpan<byte>)[0x89, (byte)'P', (byte)'N', (byte)'G'])
        || head.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF])                                    // JPEG
        || head.StartsWith("GIF87a"u8) || head.StartsWith("GIF89a"u8)
        || (head.StartsWith("RIFF"u8) && head.Length >= 12 && head[8..12].SequenceEqual("WEBP"u8))
        || head.StartsWith((ReadOnlySpan<byte>)[0x1F, 0x8B])                                          // gzip
        || head.StartsWith((ReadOnlySpan<byte>)[(byte)'7', (byte)'z', 0xBC, 0xAF, 0x27, 0x1C])
        || head.StartsWith("Rar!\u001A\u0007"u8)
        || head.StartsWith((ReadOnlySpan<byte>)[0xFD, (byte)'7', (byte)'z', (byte)'X', (byte)'Z', 0x00])
        || head.StartsWith((ReadOnlySpan<byte>)[0x28, 0xB5, 0x2F, 0xFD])                              // zstd
        || head.StartsWith((ReadOnlySpan<byte>)[0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1])      // OLE: doc, xls, msi
        || head.StartsWith("SQLite format 3\0"u8)
        || head.StartsWith((ReadOnlySpan<byte>)[0x7F, (byte)'E', (byte)'L', (byte)'F'])
        || head.StartsWith((ReadOnlySpan<byte>)[0xCA, 0xFE, 0xBA, 0xBE])                              // Java class, Mach-O universal
        || head.StartsWith((ReadOnlySpan<byte>)[0xCF, 0xFA, 0xED, 0xFE])                              // Mach-O 64-bit
        || head.StartsWith("ID3"u8) || head.StartsWith("OggS"u8) || head.StartsWith("fLaC"u8)
        || head.StartsWith("\0asm"u8)
        || (head.Length >= 12 && head[4..8].SequenceEqual("ftyp"u8));                                  // MP4, MOV, HEIC

    /// <summary>
    /// UTF-16 without a mark: mostly Latin text, so many zero bytes, all on the same side of each unit. Text in other
    /// scripts without a mark has too few zeros to tell, and is left to the other rules.
    /// </summary>
    private static TextFormat? Utf16WithoutMark(ReadOnlySpan<byte> head)
    {
        int units = head.Length / 2;
        if (units < 2)
        {
            return null;
        }

        int evenZeros = 0;
        int oddZeros = 0;
        for (int i = 0; i + 1 < head.Length; i += 2)
        {
            if (head[i] == 0)
            {
                evenZeros++;
            }

            if (head[i + 1] == 0)
            {
                oddZeros++;
            }
        }

        // At least 40 % of the units on one side, almost none on the other: a both-sides pattern is binary. Then the units
        // themselves must read as text, or a few stray zeros in a short binary head would pass.
        TextFormat format;
        if (oddZeros * 10 >= units * 4 && evenZeros * 100 <= units)
        {
            format = new TextFormat(TextEncodingKind.Utf16LittleEndian, 0);
        }
        else if (evenZeros * 10 >= units * 4 && oddZeros * 100 <= units)
        {
            format = new TextFormat(TextEncodingKind.Utf16BigEndian, 0);
        }
        else
        {
            return null;
        }

        int control = 0;
        for (int i = 0; i + 1 < head.Length; i += 2)
        {
            int unit = format.IsBigEndian ? (head[i] << 8) | head[i + 1] : head[i] | (head[i + 1] << 8);
            if ((unit < 0x20 && unit is not ('\t' or '\n' or '\r' or 0x0C or 0x1B)) || unit is 0x7F or 0xFFFE or 0xFFFF)
            {
                control++;
            }
        }

        return control * 1000L / units <= MaxControlPerMille ? format : null;
    }

    /// <summary>The head without a UTF-8 sequence cut by the end of the read.</summary>
    private static ReadOnlySpan<byte> WithoutCutSequence(ReadOnlySpan<byte> head)
    {
        for (int back = 1; back <= 3 && back <= head.Length; back++)
        {
            byte b = head[^back];
            if ((b & 0xC0) == 0x80)
            {
                continue;   // a continuation byte: its lead is further back
            }

            int needed = b >= 0xF0 ? 4 : b >= 0xE0 ? 3 : b >= 0xC0 ? 2 : 1;
            return needed > back ? head[..^back] : head;
        }

        return head;
    }

    /// <summary>
    /// Control bytes per thousand, outside tab, line breaks, form feed and escape (ANSI colours in logs). In Windows-1252
    /// the five bytes it leaves undefined count as control too.
    /// </summary>
    private static int ControlPerMille(ReadOnlySpan<byte> head, bool legacy)
    {
        int control = 0;
        foreach (byte b in head)
        {
            if ((b < 0x20 && b is not ((byte)'\t' or (byte)'\n' or (byte)'\r' or 0x0C or 0x1B)) || b == 0x7F
                || (legacy && b is 0x81 or 0x8D or 0x8F or 0x90 or 0x9D))
            {
                control++;
            }
        }

        return (int)(control * 1000L / head.Length);
    }
}

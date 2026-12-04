using System.Text;

namespace Tekium.Commander.Plugin.TextViewer;

/// <summary>How a file's bytes are text: its encoding and the byte order mark before the first line.</summary>
/// <param name="Kind">The encoding.</param>
/// <param name="BomLength">Bytes of byte order mark, zero when there is none.</param>
internal readonly record struct TextFormat(TextEncodingKind Kind, int BomLength)
{
    /// <summary>Bytes per code unit: a line break is one whole unit.</summary>
    public int UnitSize => Kind switch
    {
        TextEncodingKind.Utf16LittleEndian or TextEncodingKind.Utf16BigEndian => 2,
        TextEncodingKind.Utf32LittleEndian or TextEncodingKind.Utf32BigEndian => 4,
        TextEncodingKind.Utf8 or TextEncodingKind.Windows1252 => 1,
        _ => throw new InvalidOperationException($"Unknown encoding {Kind}."),
    };

    /// <summary>Whether the significant byte of a unit comes last.</summary>
    public bool IsBigEndian => Kind is TextEncodingKind.Utf16BigEndian or TextEncodingKind.Utf32BigEndian;

    /// <summary>Bytes one character may take at most, to cut a line before decoding it.</summary>
    public int MaxBytesPerChar => Kind == TextEncodingKind.Windows1252 ? 1 : 4;

    /// <summary>The encoding's name as shown: an identifier, never translated (invariant 11).</summary>
    public string Name => Kind switch
    {
        TextEncodingKind.Utf8 => "UTF-8",
        TextEncodingKind.Utf16LittleEndian => "UTF-16LE",
        TextEncodingKind.Utf16BigEndian => "UTF-16BE",
        TextEncodingKind.Utf32LittleEndian => "UTF-32LE",
        TextEncodingKind.Utf32BigEndian => "UTF-32BE",
        TextEncodingKind.Windows1252 => "windows-1252",
        _ => throw new InvalidOperationException($"Unknown encoding {Kind}."),
    };

    /// <summary>A decoder that replaces invalid bytes instead of failing: a damaged line still shows.</summary>
    public Encoding CreateEncoding() => Kind switch
    {
        TextEncodingKind.Utf8 => new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
        TextEncodingKind.Utf16LittleEndian => new UnicodeEncoding(bigEndian: false, byteOrderMark: false),
        TextEncodingKind.Utf16BigEndian => new UnicodeEncoding(bigEndian: true, byteOrderMark: false),
        TextEncodingKind.Utf32LittleEndian => new UTF32Encoding(bigEndian: false, byteOrderMark: false),
        TextEncodingKind.Utf32BigEndian => new UTF32Encoding(bigEndian: true, byteOrderMark: false),

        // In the runtime, outside the default set: no package, no registration needed to ask the provider directly.
        TextEncodingKind.Windows1252 => CodePagesEncodingProvider.Instance.GetEncoding(1252)
            ?? throw new InvalidOperationException("The runtime has no Windows-1252."),
        _ => throw new InvalidOperationException($"Unknown encoding {Kind}."),
    };
}

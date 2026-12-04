namespace Tekium.Commander.Plugin.TextViewer;

/// <summary>The encodings the viewer reads (docs/adr/0035 §4).</summary>
internal enum TextEncodingKind
{
    Utf8,
    Utf16LittleEndian,
    Utf16BigEndian,
    Utf32LittleEndian,
    Utf32BigEndian,

    /// <summary>The legacy fallback: every byte is a character.</summary>
    Windows1252,
}

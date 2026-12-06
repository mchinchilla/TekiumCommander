using System.Text;
using System.Text.Unicode;

namespace Tekium.Commander.Plugin.MarkdownViewer;

/// <summary>The file's bytes as text: UTF-8 or UTF-16 by their mark, else UTF-8 when valid, else Windows-1252.</summary>
internal static class MarkdownText
{
    private static ReadOnlySpan<byte> Utf8Mark => [0xEF, 0xBB, 0xBF];

    private static ReadOnlySpan<byte> Utf16LittleMark => [0xFF, 0xFE];

    private static ReadOnlySpan<byte> Utf16BigMark => [0xFE, 0xFF];

    /// <summary>A zero byte outside UTF-16 is binary, whatever the name says (docs/adr/0035 §4).</summary>
    public static bool LooksLikeText(ReadOnlySpan<byte> head) =>
        head.StartsWith(Utf16LittleMark) || head.StartsWith(Utf16BigMark) || !head.Contains((byte)0);

    public static string Decode(byte[] content)
    {
        ReadOnlySpan<byte> bytes = content;
        if (bytes.StartsWith(Utf8Mark))
        {
            return Encoding.UTF8.GetString(bytes[Utf8Mark.Length..]);
        }

        if (bytes.StartsWith(Utf16LittleMark))
        {
            return Encoding.Unicode.GetString(bytes[2..]);
        }

        if (bytes.StartsWith(Utf16BigMark))
        {
            return Encoding.BigEndianUnicode.GetString(bytes[2..]);
        }

        // The legacy code page of old text files, as the text viewer reads them; it ships with the runtime.
        return Utf8.IsValid(bytes) ? Encoding.UTF8.GetString(bytes) : CodePagesEncodingProvider.Instance.GetEncoding(1252)!.GetString(bytes);
    }
}

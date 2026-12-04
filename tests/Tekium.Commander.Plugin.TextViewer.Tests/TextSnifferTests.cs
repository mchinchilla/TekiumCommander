using System.Text;
using Xunit;

namespace Tekium.Commander.Plugin.TextViewer.Tests;

/// <summary>What counts as text, and in which encoding (docs/adr/0035 §4).</summary>
public sealed class TextSnifferTests
{
    [Theory]
    [InlineData(new byte[] { 0xEF, 0xBB, 0xBF, (byte)'a' }, (int)TextEncodingKind.Utf8, 3)]
    [InlineData(new byte[] { 0xFF, 0xFE, (byte)'a', 0 }, (int)TextEncodingKind.Utf16LittleEndian, 2)]
    [InlineData(new byte[] { 0xFE, 0xFF, 0, (byte)'a' }, (int)TextEncodingKind.Utf16BigEndian, 2)]
    [InlineData(new byte[] { 0xFF, 0xFE, 0, 0, (byte)'a', 0, 0, 0 }, (int)TextEncodingKind.Utf32LittleEndian, 4)]
    [InlineData(new byte[] { 0, 0, 0xFE, 0xFF, 0, 0, 0, (byte)'a' }, (int)TextEncodingKind.Utf32BigEndian, 4)]
    public void AByteOrderMarkSettlesIt(byte[] head, int kind, int bom) =>
        Assert.Equal(new LooksLikeText(new TextFormat((TextEncodingKind)kind, bom)), TextSniffer.Sniff(head, isWholeFile: true).Value);

    [Fact]
    public void AnEmptyFileIsText() =>
        Assert.Equal(new LooksLikeText(new TextFormat(TextEncodingKind.Utf8, 0)), TextSniffer.Sniff([], isWholeFile: true).Value);

    [Theory]
    [InlineData("using System;\r\n\r\nnamespace Demo;\r\n\tclass A { }\r\n")]
    [InlineData("<?php echo 'hola'; ?>\n")]
    [InlineData("local t = { año = 2026, ciudad = \"Ñuñoa\" } -- comentario\n")]
    [InlineData("\u001b[32mINFO\u001b[0m server started\n")]   // ANSI colours in a log
    [InlineData("日本語のテキスト\n")]
    public void Utf8TextIsUtf8(string text) =>
        Assert.Equal(new LooksLikeText(new TextFormat(TextEncodingKind.Utf8, 0)), TextSniffer.Sniff(Encoding.UTF8.GetBytes(text), isWholeFile: true).Value);

    [Fact]
    public void AUtf8SequenceCutByTheEndOfTheHeadIsStillUtf8()
    {
        byte[] bytes = Encoding.UTF8.GetBytes("precio: 10 €");   // € takes three bytes
        byte[] cut = bytes[..^1];

        Assert.Equal(new LooksLikeText(new TextFormat(TextEncodingKind.Utf8, 0)), TextSniffer.Sniff(cut, isWholeFile: false).Value);
    }

    [Fact]
    public void LegacyBytesReadAsWindows1252()
    {
        byte[] latin = [(byte)'c', (byte)'a', (byte)'f', 0xE9, (byte)' ', 0x93, (byte)'x', 0x94, (byte)'\n'];

        Assert.Equal(new LooksLikeText(new TextFormat(TextEncodingKind.Windows1252, 0)), TextSniffer.Sniff(latin, isWholeFile: true).Value);
    }

    [Fact]
    public void Utf16WithoutAMarkIsRecognized()
    {
        Assert.Equal(
            new LooksLikeText(new TextFormat(TextEncodingKind.Utf16LittleEndian, 0)),
            TextSniffer.Sniff(Encoding.Unicode.GetBytes("Hello, world\r\nline two\r\n"), isWholeFile: true).Value);
        Assert.Equal(
            new LooksLikeText(new TextFormat(TextEncodingKind.Utf16BigEndian, 0)),
            TextSniffer.Sniff(Encoding.BigEndianUnicode.GetBytes("Hello, world\r\nline two\r\n"), isWholeFile: true).Value);
    }

    [Fact]
    public void AZeroByteMakesItBinaryWhateverElse() =>
        Assert.IsType<NotText>(TextSniffer.Sniff("plain text\0with a zero"u8, isWholeFile: true).Value);

    [Theory]
    [InlineData("%PDF-1.7\n%âãÏÓ\n1 0 obj\n<< /Type /Catalog >>\nendobj\n")]
    [InlineData("GIF89a and then some bytes")]
    [InlineData("SQLite format 3\0")]
    public void AKnownBinarySignatureIsNotTextEvenIfItLooksLikeIt(string head) =>
        Assert.IsType<NotText>(TextSniffer.Sniff(Encoding.Latin1.GetBytes(head), isWholeFile: false).Value);

    [Fact]
    public void ImagesAndArchivesAreNotText()
    {
        Assert.IsType<NotText>(TextSniffer.Sniff([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A], isWholeFile: false).Value);
        Assert.IsType<NotText>(TextSniffer.Sniff([0xFF, 0xD8, 0xFF, 0xE0, (byte)'J', (byte)'F', (byte)'I', (byte)'F'], isWholeFile: false).Value);
        Assert.IsType<NotText>(TextSniffer.Sniff("PK\u0003\u0004[Content_Types].xml"u8, isWholeFile: false).Value);
    }

    [Fact]
    public void ManyControlBytesAreNotText()
    {
        byte[] noise = new byte[400];
        for (int i = 0; i < noise.Length; i++)
        {
            noise[i] = (byte)(i % 3 == 0 ? 0x01 + (i % 7) : 'a');
        }

        Assert.IsType<NotText>(TextSniffer.Sniff(noise, isWholeFile: true).Value);
    }
}

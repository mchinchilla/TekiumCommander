using System.Text;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Viewing;
using Xunit;

namespace Tekium.Commander.Plugin.TextViewer.Tests;

/// <summary>Lines read on demand, through the provider, without reading the file whole (docs/adr/0035 §5).</summary>
public sealed class TextDocumentTests
{
    [Theory]
    [InlineData("", 0)]
    [InlineData("one", 1)]
    [InlineData("one\n", 1)]
    [InlineData("one\ntwo", 2)]
    [InlineData("one\r\ntwo\r\n", 2)]
    [InlineData("\n\n", 2)]
    public async Task LinesAreCountedLikeAnEditorDoes(string text, int lines)
    {
        await using ITextDocument document = await OpenAsync(Encoding.UTF8.GetBytes(text));

        TextIndexResult result = await document.IndexAsync(int.MaxValue, CancellationToken.None);

        Assert.Equal(new TextIndexed(lines, IsComplete: true), result.Value);
    }

    [Fact]
    public async Task LinesComeBackWithoutTheirBreaks()
    {
        await using ITextDocument document = await OpenAsync("alpha\r\nbeta\n\ngamma"u8.ToArray());

        Assert.Equal(["alpha", "beta", "", "gamma"], await ReadAsync(document, 0, 10));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnyLineOfALargeFileReadsBackExactly(bool randomAccess)
    {
        var text = new StringBuilder();
        for (int i = 0; i < 20_000; i++)
        {
            text.Append("line ").Append(i).Append(i % 7 == 0 ? "\r\n" : "\n");
        }

        await using ITextDocument document = await OpenAsync(Encoding.UTF8.GetBytes(text.ToString()), randomAccess);

        Assert.Equal(["line 15000", "line 15001", "line 15002"], await ReadAsync(document, 15_000, 3));
        Assert.Equal(["line 63", "line 64", "line 65"], await ReadAsync(document, 63, 3));   // across a checkpoint
        Assert.Equal(["line 19999"], await ReadAsync(document, 19_999, 5));                     // fewer at the end
        Assert.Empty(await ReadAsync(document, 25_000, 5));                                     // past the end
        Assert.Equal(new TextIndexed(20_000, true), (await document.IndexAsync(int.MaxValue, CancellationToken.None)).Value);
    }

    [Fact]
    public async Task IndexingStopsWhereItWasAsked()
    {
        var text = new StringBuilder();
        for (int i = 0; i < 100_000; i++)
        {
            text.Append("a line of some length to fill several chunks ").Append(i).Append('\n');
        }

        await using ITextDocument document = await OpenAsync(Encoding.UTF8.GetBytes(text.ToString()));

        TextIndexed partial = Assert.IsType<TextIndexed>((await document.IndexAsync(100, CancellationToken.None)).Value);

        Assert.False(partial.IsComplete);
        Assert.InRange(partial.LineCount, 100, 100_000 - 1);
    }

    [Fact]
    public async Task ALongLineIsCutBeforeItIsDecoded()
    {
        string longLine = new('x', 300_000);
        await using ITextDocument document = await OpenAsync(Encoding.UTF8.GetBytes(longLine + "\nafter\n"));

        TextReadResult result = await document.ReadLinesAsync(0, 2, 1000, CancellationToken.None);

        IReadOnlyList<string> lines = Assert.IsType<LinesRead>(result.Value).Lines;
        Assert.Equal(new string('x', 1000), lines[0]);
        Assert.Equal("after", lines[1]);
    }

    [Fact]
    public async Task Utf16WithAMarkReadsAsText()
    {
        byte[] bytes = [.. Encoding.Unicode.Preamble, .. Encoding.Unicode.GetBytes("año\r\nñandú\r\n")];
        await using ITextDocument document = await OpenAsync(bytes);

        Assert.Equal("UTF-16LE", document.EncodingName);
        Assert.Equal(["año", "ñandú"], await ReadAsync(document, 0, 10));
    }

    [Fact]
    public async Task Utf16BigEndianFindsBreaksOnlyOnWholeUnits()
    {
        // U+0A0A has 0x0A in both bytes: not a break.
        byte[] bytes = [.. Encoding.BigEndianUnicode.Preamble, .. Encoding.BigEndianUnicode.GetBytes("aਊb\nc")];
        await using ITextDocument document = await OpenAsync(bytes);

        Assert.Equal(["aਊb", "c"], await ReadAsync(document, 0, 10));
    }

    [Fact]
    public async Task AUtf8MarkIsNotPartOfTheFirstLine()
    {
        await using ITextDocument document = await OpenAsync([.. Encoding.UTF8.Preamble, .. "first\nsecond"u8]);

        Assert.Equal(["first", "second"], await ReadAsync(document, 0, 10));
    }

    [Fact]
    public async Task LegacyBytesDecodeAsWindows1252()
    {
        await using ITextDocument document = await OpenAsync([(byte)'c', (byte)'a', (byte)'f', 0xE9, (byte)' ', 0x80, (byte)'\n']);

        Assert.Equal("windows-1252", document.EncodingName);
        Assert.Equal(["café €"], await ReadAsync(document, 0, 1));
    }

    [Fact]
    public async Task DisposingReleasesTheFile()
    {
        var provider = new BytesProvider(randomAccess: true);
        ITextDocument document = await OpenAsync(provider, "a\nb"u8.ToArray());

        await document.DisposeAsync();

        Assert.Equal(0, provider.OpenHandles);
    }

    [Fact]
    public async Task ASequentialHandleReopensOnlyToGoBack()
    {
        var text = new StringBuilder();
        for (int i = 0; i < 10_000; i++)
        {
            text.Append("line ").Append(i).Append('\n');
        }

        var provider = new BytesProvider(randomAccess: false);
        await using ITextDocument document = await OpenAsync(provider, Encoding.UTF8.GetBytes(text.ToString()));
        int opensBefore = provider.Opens;

        Assert.Equal(["line 9000"], await ReadAsync(document, 9000, 1));
        Assert.Equal(["line 10"], await ReadAsync(document, 10, 1));

        Assert.True(provider.Opens > opensBefore);
        Assert.InRange(provider.OpenHandles, 1, 2);   // the index's cursor and the lines' cursor
    }

    [Fact]
    public async Task OnASequentialHandleIndexingAndReadingDoNotSendEachOtherBack()
    {
        var text = new StringBuilder();
        for (int i = 0; i < 200_000; i++)
        {
            text.Append("line ").Append(i).Append('\n');
        }

        var provider = new BytesProvider(randomAccess: false);
        await using ITextDocument document = await OpenAsync(provider, Encoding.UTF8.GetBytes(text.ToString()));

        // As the viewer does: the index moves on in steps while the screen keeps reading near the top.
        int known = 0;
        for (int step = 0; step < 20; step++)
        {
            known = Assert.IsType<TextIndexed>((await document.IndexAsync(known + 10_000, CancellationToken.None)).Value).LineCount;
            Assert.Equal(["line 5"], await ReadAsync(document, 5, 1));
        }

        // One open for the probe's handle, one for the lines' cursor, one more each time the screen went back to line 5.
        Assert.InRange(provider.Opens, 1, 25);
    }

    private static Task<ITextDocument> OpenAsync(byte[] content, bool randomAccess = true) =>
        OpenAsync(new BytesProvider(randomAccess), content);

    private static async Task<ITextDocument> OpenAsync(BytesProvider provider, byte[] content)
    {
        VfsPath path = provider.Add("/file", content);
        byte[] head = content.Length <= ViewerProbe.HeadLength ? content : content[..ViewerProbe.HeadLength];
        var probe = new ViewerProbe("file", content.Length, head);
        OpenViewResult result = await new TextFileViewer().OpenAsync(new ViewerSource(provider, path, probe), CancellationToken.None);
        return Assert.IsType<TextView>(result.Value).Document;
    }

    private static async Task<IReadOnlyList<string>> ReadAsync(ITextDocument document, int first, int count)
    {
        TextReadResult result = await document.ReadLinesAsync(first, count, 10_000, CancellationToken.None);
        return Assert.IsType<LinesRead>(result.Value).Lines;
    }
}

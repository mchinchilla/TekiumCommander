using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Core.Search;
using Xunit;

namespace Tekium.Commander.Core.Tests.Search;

/// <summary>What a selection in a text document copies (docs/adr/0068).</summary>
public sealed class TextDocumentCopierTests
{
    private const int Plenty = 10_000_000;

    [Fact]
    public async Task PartOfOneLine() =>
        Assert.Equal("ell", await TextAsync(["hello"], new(0, 1), new(0, 4)));

    [Fact]
    public async Task SeveralLinesAreJoinedByTheBreakGiven() =>
        Assert.Equal("llo\r\n\r\nwo", await TextAsync(["hello", "", "world"], new(0, 2), new(2, 2), lineBreak: "\r\n"));

    [Fact]
    public async Task TabsAreKept() =>
        Assert.Equal("a\tb", await TextAsync(["a\tb"], new(0, 0), new(0, 3)));

    [Fact]
    public async Task AnEndAtTheStartOfALineTakesTheBreakBeforeIt() =>
        Assert.Equal("one\n", await TextAsync(["one", "two"], new(0, 0), new(1, 0)));

    [Fact]
    public async Task ToTheEndOfTheFileWhateverItsLength()
    {
        string[] lines = new string[1000];
        for (int i = 0; i < lines.Length; i++)
        {
            lines[i] = "line " + i;
        }

        Assert.Equal(string.Join('\n', lines), await TextAsync(lines, new(0, 0), TextDocumentCopier.EndOfFile));
    }

    [Fact]
    public async Task ALineLongerThanOneReadIsCopiedWhole()
    {
        string line = new string('x', TextDocumentCopier.CharsPerLine * 3) + "end";

        Assert.Equal("a\n" + line + "\nb", await TextAsync(["a", line, "b"], new(0, 0), TextDocumentCopier.EndOfFile));
        Assert.Equal("xend\nb", await TextAsync([line, "b"], new(0, line.Length - 4), new(1, 1)));
    }

    [Fact]
    public async Task AColumnPastTheLineIsItsEnd() =>
        Assert.Equal("\nb", await TextAsync(["a", "b"], new(0, int.MaxValue), new(1, int.MaxValue)));

    [Fact]
    public async Task AnEmptyFileCopiesNothing() =>
        Assert.Equal("", await TextAsync([], new(0, 0), TextDocumentCopier.EndOfFile));

    [Theory]
    [InlineData(7, true)]
    [InlineData(6, false)]
    public async Task PastTheLimitNothingIsCopied(int limit, bool fits)
    {
        await using var document = new LinesDocument(["abc", "def"]);

        TextCopyResult result = await TextDocumentCopier.CopyAsync(document, new(0, 0), TextDocumentCopier.EndOfFile, "\n", limit, TestContext.Current.CancellationToken);

        Assert.Equal(fits ? new TextCopied("abc\ndef") : new TextTooLong(limit), result.Value);
    }

    [Fact]
    public async Task OneLinePastTheLimitIsNotCopiedEither()
    {
        await using var document = new LinesDocument([new string('x', TextDocumentCopier.CharsPerLine * 2)]);

        TextCopyResult result = await TextDocumentCopier.CopyAsync(document, new(0, 0), TextDocumentCopier.EndOfFile, "\n", TextDocumentCopier.CharsPerLine + 5, TestContext.Current.CancellationToken);

        Assert.IsType<TextTooLong>(result.Value);
    }

    [Fact]
    public async Task ACancelledCopySaysSo()
    {
        await using var document = new LinesDocument(["abc"]);

        TextCopyResult result = await TextDocumentCopier.CopyAsync(document, new(0, 0), TextDocumentCopier.EndOfFile, "\n", Plenty, new CancellationToken(canceled: true));

        Assert.IsType<Cancelled>(result.Value);
    }

    private static async Task<string> TextAsync(string[] lines, TextPosition from, TextPosition to, string lineBreak = "\n")
    {
        await using var document = new LinesDocument(lines);
        TextCopyResult result = await TextDocumentCopier.CopyAsync(document, from, to, lineBreak, Plenty, TestContext.Current.CancellationToken);
        return Assert.IsType<TextCopied>(result.Value).Text;
    }
}

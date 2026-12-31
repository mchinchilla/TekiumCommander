using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.Core.Search;
using Xunit;

namespace Tekium.Commander.Core.Tests.Search;

/// <summary>What a selection across pages copies (docs/adr/0068).</summary>
public sealed class PageTextCopierTests
{
    [Fact]
    public async Task FromOnePageToAnother() =>
        Assert.Equal("ond\n\nfir", Copied(await CopyAsync(["second", "", "first"], new(0, 3), new(2, 3))));

    [Fact]
    public async Task BreaksAreTheSystemsAndAHyphenAtALinesEndShows() =>
        Assert.Equal("exam-\nple\nend", Copied(await CopyAsync(["exam\u0002\r\nple\r\nend"], new(0, 0), new(0, int.MaxValue))));

    [Fact]
    public async Task PastTheLimitNothingIsCopied() =>
        Assert.Equal(new TextTooLong(5), (await CopyAsync(["abc", "def"], new(0, 0), new(1, 3), 5)).Value);

    [Fact]
    public async Task APageThatCannotBeReadIsSaidNotSkipped() =>
        Assert.IsType<Unreadable>((await CopyAsync(["a", null, "c"], new(0, 0), new(2, 1))).Value);

    [Fact]
    public async Task PagesWithNoTextCopyNothingNotTheirBreaks() =>
        Assert.Equal("", Copied(await CopyAsync(["", "\r\n", ""], new(0, 0), new(2, int.MaxValue))));

    private static string Copied(TextCopyResult result) => Assert.IsType<TextCopied>(result.Value).Text;

    private static ValueTask<TextCopyResult> CopyAsync(string?[] pages, PagePlace from, PagePlace to, int limit = 1000) =>
        PageTextCopier.CopyAsync(new Pages(pages), from, to, "\n", limit, TestContext.Current.CancellationToken);

    private sealed class Pages(string?[] pages) : IPageText
    {
        public ValueTask<PageTextResult> ReadTextAsync(int index, CancellationToken cancellationToken) =>
            pages[index] is { } text
                ? new(new PageText(text, new PageTextBox[text.Length]))
                : new(new Unreadable(VfsPath.Local("/a.pdf"), UnreadableReason.Damaged));
    }
}

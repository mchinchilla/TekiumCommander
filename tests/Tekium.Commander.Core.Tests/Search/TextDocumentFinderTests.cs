using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Core.Search;
using Xunit;

namespace Tekium.Commander.Core.Tests.Search;

/// <summary>
/// Find next and Find previous over a text read by lines (docs/adr/0061): from a position, to the end or the start of
/// the file, and round to where it began, so one match anywhere is always reached.
/// </summary>
public sealed class TextDocumentFinderTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    private static ContentMatcher Matcher(string text, bool regex = false) =>
        ContentMatcher.Create(new ContentQuery(text, false, false, regex, SearchEncodings.Utf8)) switch
        {
            ContentMatcherReady ready => ready.Matcher,
            ContentPatternInvalid invalid => throw new InvalidOperationException(invalid.Reason),
        };

    /// <summary>Lines "line 0", "line 1"…; those in <paramref name="with"/> also say "needle".</summary>
    private static LinesDocument Document(int count, params int[] with)
    {
        string[] lines = new string[count];
        for (int i = 0; i < count; i++)
        {
            lines[i] = Array.IndexOf(with, i) >= 0 ? $"line {i} needle and needle" : $"line {i}";
        }

        return new LinesDocument(lines);
    }

    private static async Task<TextFindHit> HitAsync(LinesDocument document, string text, TextPosition from, bool forward) =>
        Assert.IsType<TextFindHit>((await TextDocumentFinder.FindAsync(document, Matcher(text), from, forward, None)).Value);

    [Fact]
    public async Task NextFindsItOnTheSameLineAfterTheColumn()
    {
        await using LinesDocument document = Document(10, 3);

        TextFindHit first = await HitAsync(document, "needle", new TextPosition(3, 0), forward: true);
        TextFindHit second = await HitAsync(document, "needle", new TextPosition(3, first.Start + first.Length), forward: true);

        Assert.Equal((3, 7, 6, false), (first.Line, first.Start, first.Length, first.Wrapped));
        Assert.Equal("line 3 needle and needle", first.Text);
        Assert.Equal((3, 18, 6, false), (second.Line, second.Start, second.Length, second.Wrapped));
    }

    [Fact]
    public async Task NextGoesOnThroughLaterLinesHoweverFar()
    {
        await using LinesDocument document = Document(5000, 4321);

        TextFindHit hit = await HitAsync(document, "needle", new TextPosition(2, 0), forward: true);

        Assert.Equal((4321, 10, false), (hit.Line, hit.Start, hit.Wrapped));
    }

    [Fact]
    public async Task NextPastTheLastMatchComesRoundFromTheStartAndSaysSo()
    {
        await using LinesDocument document = Document(2000, 5, 1500);

        TextFindHit hit = await HitAsync(document, "needle", new TextPosition(1500, 22), forward: true);

        Assert.Equal((5, 7, true), (hit.Line, hit.Start, hit.Wrapped));
    }

    [Fact]
    public async Task TheOnlyMatchIsFoundAgainFromItself()
    {
        await using var document = new LinesDocument("a", "one needle", "b");

        TextFindHit next = await HitAsync(document, "needle", new TextPosition(1, 10), forward: true);
        TextFindHit previous = await HitAsync(document, "needle", new TextPosition(1, 4), forward: false);

        Assert.Equal((1, 4, true), (next.Line, next.Start, next.Wrapped));
        Assert.Equal((1, 4, true), (previous.Line, previous.Start, previous.Wrapped));
    }

    [Fact]
    public async Task PreviousFindsTheOneBeforeOnTheSameLineThenOnEarlierLines()
    {
        await using LinesDocument document = Document(3000, 40, 2900);

        TextFindHit same = await HitAsync(document, "needle", new TextPosition(2900, 21), forward: false);
        TextFindHit earlier = await HitAsync(document, "needle", new TextPosition(2900, 10), forward: false);

        Assert.Equal((2900, 10, false), (same.Line, same.Start, same.Wrapped));
        Assert.Equal((40, 19, false), (earlier.Line, earlier.Start, earlier.Wrapped));
    }

    [Fact]
    public async Task PreviousBeforeTheFirstMatchComesRoundFromTheEnd()
    {
        await using LinesDocument document = Document(3000, 40, 2900);

        TextFindHit hit = await HitAsync(document, "needle", new TextPosition(40, 7), forward: false);

        Assert.Equal((2900, 21, true), (hit.Line, hit.Start, hit.Wrapped));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhatIsNowhereIsNotFoundAfterReadingEveryLineOnce(bool forward)
    {
        await using LinesDocument document = Document(1000);

        TextFindResult result = await TextDocumentFinder.FindAsync(document, Matcher("needle"), new TextPosition(500, 2), forward, None);

        Assert.Equal(new TextNotFound(false), result.Value);
        Assert.InRange(document.Reads, 1, (1000 / TextDocumentFinder.LinesPerRead) + 3);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnEmptyFileHasNothing(bool forward)
    {
        await using var document = new LinesDocument();

        TextFindResult result = await TextDocumentFinder.FindAsync(document, Matcher("x"), new TextPosition(0, 0), forward, None);

        Assert.Equal(new TextNotFound(false), result.Value);
    }

    [Fact]
    public async Task ALineLongerThanWhatIsReadIsSearchedThatFarAndSaidSo()
    {
        await using var document = new LinesDocument(new string('a', TextDocumentFinder.MaxChars) + " needle");

        TextFindResult result = await TextDocumentFinder.FindAsync(document, Matcher("needle"), new TextPosition(0, 0), true, None);

        Assert.Equal(new TextNotFound(true), result.Value);
    }

    [Fact]
    public async Task ARegularExpressionMatchesWithinEachLine()
    {
        await using var document = new LinesDocument("alpha", "beta 42", "gamma");

        TextFindHit hit = Assert.IsType<TextFindHit>(
            (await TextDocumentFinder.FindAsync(document, Matcher(@"\d+$", regex: true), new TextPosition(0, 0), true, None)).Value);

        Assert.Equal((1, 5, 2), (hit.Line, hit.Start, hit.Length));
    }

    [Fact]
    public async Task AReadThatFailsEndsTheSearchWithThatAnswer()
    {
        string[] lines = new string[600];
        Array.Fill(lines, "x");
        await using var document = new LinesDocument(lines) { FailsAt = 400 };

        TextFindResult result = await TextDocumentFinder.FindAsync(document, Matcher("needle"), new TextPosition(0, 0), true, None);

        Assert.Equal(new Failed(VfsPath.Local("/lines"), 5), result.Value);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACancelledSearchSaysCancelled(bool forward)
    {
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();

        await using LinesDocument document = Document(100, 50);

        TextFindResult result = await TextDocumentFinder.FindAsync(document, Matcher("needle"), new TextPosition(0, 0), forward, stop.Token);

        Assert.IsType<Cancelled>(result.Value);
    }
}

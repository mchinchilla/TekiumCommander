using Tekium.Commander.Core.Search;
using Xunit;

namespace Tekium.Commander.Core.Tests.Search;

/// <summary>
/// Where the text is within one span (docs/adr/0061): what a viewer's Find next and Find previous walk. The same rules
/// as finding it in a file, so what Alt+F7 found is found again in the viewer.
/// </summary>
public sealed class ContentMatcherFindTests
{
    private static ContentMatcher Matcher(string text, bool caseSensitive = false, bool wholeWords = false, bool regex = false) =>
        ContentMatcher.Create(new ContentQuery(text, caseSensitive, wholeWords, regex, SearchEncodings.Utf8)) switch
        {
            ContentMatcherReady ready => ready.Matcher,
            ContentPatternInvalid invalid => throw new InvalidOperationException(invalid.Reason),
        };

    private static TextMatch? Next(ContentMatcher matcher, string text, int from) =>
        matcher.TryFindNext(text, from, out TextMatch match) ? match : null;

    private static TextMatch? Previous(ContentMatcher matcher, string text, int before) =>
        matcher.TryFindPrevious(text, before, out TextMatch match) ? match : null;

    [Fact]
    public void NextIsTheFirstMatchAtOrAfterThePosition()
    {
        ContentMatcher matcher = Matcher("ab");
        const string text = "ab xx AB xab";

        Assert.Equal(new TextMatch(0, 2), Next(matcher, text, 0));
        Assert.Equal(new TextMatch(6, 2), Next(matcher, text, 1));   // case ignored
        Assert.Equal(new TextMatch(6, 2), Next(matcher, text, 6));
        Assert.Equal(new TextMatch(10, 2), Next(matcher, text, 7));
        Assert.Null(Next(matcher, text, 11));
        Assert.Null(Next(matcher, text, text.Length));
        Assert.Null(Next(matcher, text, text.Length + 5));
    }

    [Fact]
    public void PreviousIsTheLastMatchStartingBeforeThePosition()
    {
        ContentMatcher matcher = Matcher("ab");
        const string text = "ab xx AB xab";

        Assert.Equal(new TextMatch(10, 2), Previous(matcher, text, text.Length));
        Assert.Equal(new TextMatch(6, 2), Previous(matcher, text, 10));
        Assert.Equal(new TextMatch(0, 2), Previous(matcher, text, 6));
        Assert.Null(Previous(matcher, text, 0));
    }

    [Fact]
    public void CaseCountsWhenAsked()
    {
        ContentMatcher matcher = Matcher("Ab", caseSensitive: true);

        Assert.Equal(new TextMatch(6, 2), Next(matcher, "ab AB Ab", 0));
        Assert.Null(Next(matcher, "ab AB", 0));
    }

    [Fact]
    public void WholeWordsSkipTheTextInsideAnotherWord()
    {
        ContentMatcher matcher = Matcher("cat", wholeWords: true);
        const string text = "concat cat_ (cat) cat";

        Assert.Equal(new TextMatch(13, 3), Next(matcher, text, 0));
        Assert.Equal(new TextMatch(18, 3), Next(matcher, text, 14));
        Assert.Equal(new TextMatch(13, 3), Previous(matcher, text, 18));
        Assert.Null(Previous(matcher, text, 13));
    }

    [Fact]
    public void ARegularExpressionGivesTheLengthOfWhatMatched()
    {
        ContentMatcher matcher = Matcher(@"v\d+", regex: true);
        const string text = "v1 and V203, v";

        Assert.Equal(new TextMatch(0, 2), Next(matcher, text, 0));
        Assert.Equal(new TextMatch(7, 4), Next(matcher, text, 1));
        Assert.Equal(new TextMatch(7, 4), Previous(matcher, text, text.Length));
        Assert.Null(Next(matcher, text, 8));
    }

    [Fact]
    public void AnchorsSeeTheWholeTextNotOnlyWhatFollowsThePosition()
    {
        // From position 3, "^b" must not match the b at 3: the line starts at 0.
        Assert.Null(Next(Matcher("^b", regex: true), "aaab", 3));
        Assert.Equal(new TextMatch(4, 3), Next(Matcher(@"\bcat\b", regex: true), "cat cat", 1));
    }

    [Theory]
    [InlineData("a*")]
    [InlineData("^")]
    [InlineData("x?")]
    public void AnEmptyMatchIsNoMatchSoNextNeverStaysInPlace(string pattern)
    {
        ContentMatcher matcher = Matcher(pattern, regex: true);

        Assert.Null(Next(matcher, "bbb", 0));
        Assert.Null(Previous(matcher, "bbb", 3));
    }

    [Fact]
    public void AnEmptyMatchIsSkippedOnTheWayToARealOne()
    {
        ContentMatcher matcher = Matcher("a*", regex: true);

        Assert.Equal(new TextMatch(2, 2), Next(matcher, "bbaab", 0));
        Assert.Equal(new TextMatch(2, 2), Previous(matcher, "bbaab", 5));
    }

    [Theory]
    [InlineData("cat", false, false, false)]
    [InlineData("Cat", true, false, false)]
    [InlineData("cat", false, true, false)]
    [InlineData(@"c.t\b", false, false, true)]
    [InlineData(@"^\s*cat", true, false, true)]
    public void WhatIsFoundInAFileIsFoundInTheViewerAndTheOtherWayRound(string query, bool caseSensitive, bool wholeWords, bool regex)
    {
        ContentMatcher matcher = Matcher(query, caseSensitive, wholeWords, regex);
        string[] lines = ["cat", "Cat", "concat", "cat_", "the cat sat", "  cat", "cot", "c", "", "CAT.", "x cut", "caT5"];

        foreach (string line in lines)
        {
            Assert.Equal(matcher.Matches(line, carried: false, final: true), Next(matcher, line, 0) is not null);
        }
    }
}

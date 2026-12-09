using Tekium.Commander.Core.Search;
using Xunit;

namespace Tekium.Commander.Core.Tests.Search;

/// <summary>
/// Which names a search keeps (docs/adr/0059), as in Total Commander: globs or plain text separated by <c>;</c>, what
/// follows <c>|</c> left out, empty for everything; or a regular expression.
/// </summary>
public sealed class NameMatcherTests
{
    private static NameMatcher Matcher(string text, bool regex = false) =>
        NameMatcher.Create(text, regex) switch
        {
            NameMatcherReady ready => ready.Matcher,
            NamePatternInvalid invalid => throw new InvalidOperationException(invalid.Reason),
        };

    [Theory]
    [InlineData("", "anything.txt", true)]
    [InlineData("*", "anything.txt", true)]
    [InlineData("*.*", "Makefile", true)]
    [InlineData("*.zip", "Backup.ZIP", true)]
    [InlineData("*.zip", "backup.zip.part", false)]
    [InlineData("*.zip;*.7z", "a.7z", true)]
    [InlineData("informe", "Informe final.pdf", true)]
    [InlineData("*.cs | *Tests.cs", "Parser.cs", true)]
    [InlineData("*.cs | *Tests.cs", "ParserTests.cs", false)]
    [InlineData("| *.tmp", "notes.txt", true)]
    [InlineData("| *.tmp", "notes.tmp", false)]
    public void GlobsAndTextAsInTotalCommander(string pattern, string name, bool kept) =>
        Assert.Equal(kept, Matcher(pattern).Matches(name));

    [Fact]
    public void ARegularExpressionMatchesAnywhereInTheNameIgnoringCase()
    {
        NameMatcher matcher = Matcher(@"^report-\d{4}\.pdf$", regex: true);

        Assert.True(matcher.Matches("Report-2026.PDF"));
        Assert.False(matcher.Matches("report-26.pdf"));
    }

    [Fact]
    public void AnInvalidRegularExpressionIsAnAnswer() =>
        Assert.IsType<NamePatternInvalid>(NameMatcher.Create("[a-", regex: true).Value);

    [Fact]
    public void EverythingIsKnownWithoutMatching()
    {
        Assert.True(Matcher("").IsAll);
        Assert.True(Matcher(" * ").IsAll);
        Assert.True(Matcher("*.*").IsAll);
        Assert.False(Matcher("*.cs").IsAll);
    }
}

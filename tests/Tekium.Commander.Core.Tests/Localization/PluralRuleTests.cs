using Tekium.Commander.Core.Localization;
using Xunit;

namespace Tekium.Commander.Core.Tests.Localization;

/// <summary>Plural-Forms expressions as Poedit writes them (CLDR-derived), for 2-, 3- and 6-form languages.</summary>
public sealed class PluralRuleTests
{
    private const string English = "nplurals=2; plural=(n != 1);";
    private const string Russian = "nplurals=3; plural=(n%10==1 && n%100!=11 ? 0 : n%10>=2 && n%10<=4 && (n%100<10 || n%100>=20) ? 1 : 2);";
    private const string Polish = "nplurals=3; plural=(n==1 ? 0 : n%10>=2 && n%10<=4 && (n%100<10 || n%100>=20) ? 1 : 2);";
    private const string Arabic = "nplurals=6; plural=(n==0 ? 0 : n==1 ? 1 : n==2 ? 2 : n%100>=3 && n%100<=10 ? 3 : n%100>=11 ? 4 : 5);";

    [Theory]
    [InlineData(English, 0, 1)]
    [InlineData(English, 1, 0)]
    [InlineData(English, 2, 1)]
    [InlineData(Russian, 1, 0)]
    [InlineData(Russian, 21, 0)]
    [InlineData(Russian, 11, 2)]
    [InlineData(Russian, 3, 1)]
    [InlineData(Russian, 24, 1)]
    [InlineData(Russian, 14, 2)]
    [InlineData(Russian, 5, 2)]
    [InlineData(Polish, 1, 0)]
    [InlineData(Polish, 22, 1)]
    [InlineData(Polish, 12, 2)]
    [InlineData(Polish, 25, 2)]
    [InlineData(Arabic, 0, 0)]
    [InlineData(Arabic, 1, 1)]
    [InlineData(Arabic, 2, 2)]
    [InlineData(Arabic, 7, 3)]
    [InlineData(Arabic, 11, 4)]
    [InlineData(Arabic, 99, 4)]
    [InlineData(Arabic, 100, 5)]
    [InlineData(Arabic, 102, 5)]
    public void SelectsTheForm(string header, long n, int expected)
    {
        Assert.True(PluralRule.TryParse(header, out PluralRule? rule));
        Assert.Equal(expected, rule.Select(n));
    }

    [Theory]
    [InlineData(English, 2)]
    [InlineData(Russian, 3)]
    [InlineData(Arabic, 6)]
    public void ReadsTheNumberOfForms(string header, int count)
    {
        Assert.True(PluralRule.TryParse(header, out PluralRule? rule));
        Assert.Equal(count, rule.FormCount);
    }

    [Theory]
    [InlineData("nplurals=2; plural=(n !=;")]
    [InlineData("plural=(n != 1);")]
    [InlineData("nplurals=x; plural=n;")]
    [InlineData("nplurals=2; plural=(n / 0);")]
    [InlineData("")]
    public void RejectsMalformedHeaders(string header) => Assert.False(PluralRule.TryParse(header, out _));

    [Fact]
    public void SelectionIsClampedToTheFormCount()
    {
        Assert.True(PluralRule.TryParse("nplurals=2; plural=(n > 1 ? 5 : 0);", out PluralRule? rule));
        Assert.Equal(1, rule.Select(3));
    }

    [Fact]
    public void GermanicFallbackMatchesEnglish()
    {
        Assert.Equal(0, PluralRule.Germanic.Select(1));
        Assert.Equal(1, PluralRule.Germanic.Select(0));
    }
}

using Tekium.Commander.Core.Listing;
using Xunit;

namespace Tekium.Commander.Core.Tests.Listing;

public sealed class NamePatternTests
{
    [Theory]
    [InlineData("*.cs", "Program.cs", true)]
    [InlineData("*.cs", "Program.CS", true)]
    [InlineData("*.cs", "Program.csx", false)]
    [InlineData("a?c", "abc", true)]
    [InlineData("a?c", "ac", false)]
    [InlineData("*", "", true)]
    [InlineData("*informe*2026*", "mi_informe_final_2026.pdf", true)]
    [InlineData("*.*", "README", false)]
    [InlineData("report", "Annual REPORT.pdf", true)]
    [InlineData("report", "rep.pdf", false)]
    [InlineData("", "anything", true)]
    [InlineData("año", "Informe AÑO.pdf", true)]
    public void Matches(string pattern, string name, bool expected) =>
        Assert.Equal(expected, NamePattern.Parse(pattern).Matches(name));

    [Fact]
    public void EmptyPatternMatchesEverything() => Assert.True(NamePattern.All.IsAll);
}

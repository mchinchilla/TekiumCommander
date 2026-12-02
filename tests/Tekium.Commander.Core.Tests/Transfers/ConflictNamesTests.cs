using Tekium.Commander.Core.Transfers;
using Xunit;

namespace Tekium.Commander.Core.Tests.Transfers;

public sealed class ConflictNamesTests
{
    [Theory]
    [InlineData("report.txt", 2, "report (2).txt")]
    [InlineData("report.txt", 7, "report (7).txt")]
    [InlineData("README", 2, "README (2)")]
    [InlineData(".bashrc", 2, ".bashrc (2)")]
    [InlineData(".config.json", 2, ".config (2).json")]
    [InlineData("backup.tar.gz", 2, "backup (2).tar.gz")]
    [InlineData("photo.JPG", 3, "photo (3).JPG")]
    [InlineData("name.", 2, "name. (2)")]
    public void AlternativeKeepsTheExtension(string name, int attempt, string expected) =>
        Assert.Equal(expected, ConflictNames.Alternative(name, attempt));

    [Fact]
    public void FoldersGetTheNumberAtTheEnd() =>
        Assert.Equal("v1.2 (2)", ConflictNames.Alternative("v1.2", 2, isDirectory: true));

    [Fact]
    public void AttemptStartsAtTwo() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => ConflictNames.Alternative("a.txt", 1));
}

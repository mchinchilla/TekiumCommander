using Tekium.Commander.Core.Paths;
using Xunit;

namespace Tekium.Commander.Core.Tests.Paths;

/// <summary>A name typed for F7 and Shift+F6 (docs/adr/0053), and what the rename dialog selects of the current one.</summary>
public sealed class EntryNamesTests
{
    [Theory]
    [InlineData("a.txt", true)]
    [InlineData("  spaced  ", true)]
    [InlineData(".bashrc", true)]
    [InlineData("", false)]
    [InlineData(".", false)]
    [InlineData("..", false)]
    [InlineData("a/b", false)]
    [InlineData("a\0b", false)]
    public void ANameIsOneSegment(string name, bool valid) =>
        Assert.Equal(valid, EntryNames.IsValid(name, windows: false));

    /// <summary>Windows drops a trailing dot or space from a path, so "x." would rename "x" to itself and say it did.</summary>
    [Theory]
    [InlineData("a.txt", true)]
    [InlineData("a.", false)]
    [InlineData("a ", false)]
    [InlineData(" a", true)]
    [InlineData("a:b", false)]
    [InlineData("a\\b", false)]
    [InlineData("a*b", false)]
    [InlineData("a?b", false)]
    [InlineData("a<b", false)]
    [InlineData("a|b", false)]
    [InlineData("a\"b", false)]
    public void OnAWindowsDiskTheSystemsRulesApply(string name, bool valid) =>
        Assert.Equal(valid, EntryNames.IsValid(name, windows: true));

    [Theory]
    [InlineData("a.", true)]
    [InlineData("a:b", true)]
    [InlineData("a\\b", true)]
    public void ElsewhereOnlyTheSeparatorIsRefused(string name, bool valid) =>
        Assert.Equal(valid, EntryNames.IsValid(name, windows: false));

    [Theory]
    [InlineData("report.txt", false, 6)]
    [InlineData("archive.tar.gz", false, 11)]
    [InlineData("README", false, 6)]
    [InlineData(".bashrc", false, 7)]
    [InlineData(".config.json", false, 7)]
    [InlineData("trailing.", false, 8)]
    [InlineData("photos.2024", true, 11)]
    public void TheStemIsSelectedForAFileAndTheWholeNameForAFolder(string name, bool folder, int length) =>
        Assert.Equal(length, EntryNames.StemLength(name, folder));
}

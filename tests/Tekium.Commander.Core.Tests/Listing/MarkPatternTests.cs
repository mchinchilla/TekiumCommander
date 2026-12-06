using Tekium.Commander.Core.Listing;
using Xunit;

namespace Tekium.Commander.Core.Tests.Listing;

/// <summary>The pattern typed after + or − to mark or unmark by name (docs/adr/0050).</summary>
public sealed class MarkPatternTests
{
    [Theory]
    [InlineData("*.cs", "Program.cs", true)]
    [InlineData("*.cs", "notes.txt", false)]
    [InlineData("*.jpg;*.png", "photo.PNG", true)]
    [InlineData("*.jpg;*.png", "photo.jpg", true)]
    [InlineData("*.jpg;*.png", "photo.gif", false)]
    [InlineData("*.jpg; *.png", "photo.png", true)]
    [InlineData(" *.cs ", "Program.cs", true)]
    [InlineData("informe", "mi_informe.pdf", true)]
    [InlineData("*", "README", true)]
    [InlineData("*.cs;;", "Program.cs", true)]
    public void Matches(string pattern, string name, bool expected)
    {
        Assert.True(MarkPattern.TryParse(pattern, out MarkPattern? parsed));
        Assert.Equal(expected, parsed.Matches(name));
    }

    /// <summary>Nothing typed is a cancel, not "everything": an empty filter means all, an empty mark means none.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(";")]
    [InlineData(" ; ;")]
    public void NothingTypedIsNoPattern(string pattern) => Assert.False(MarkPattern.TryParse(pattern, out _));
}

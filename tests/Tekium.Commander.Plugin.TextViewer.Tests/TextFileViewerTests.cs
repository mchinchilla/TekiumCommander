using System.Text;
using Tekium.Commander.Abstractions.Viewing;
using Xunit;

namespace Tekium.Commander.Plugin.TextViewer.Tests;

/// <summary>How sure the text viewer is (docs/adr/0035 §3): the content decides, the name only adds confidence.</summary>
public sealed class TextFileViewerTests
{
    private readonly TextFileViewer _viewer = new();

    [Theory]
    [InlineData("Program.cs")]
    [InlineData("Index.cshtml")]
    [InlineData("index.html")]
    [InlineData("init.lua")]
    [InlineData("api.php")]
    [InlineData("Makefile")]
    [InlineData(".gitignore")]
    [InlineData("LICENSE")]
    [InlineData("NOTES.TXT")]
    public void AKnownTextNameWithTextContentIsConfirmed(string name) =>
        Assert.Equal(new Matched(TextFileViewer.Confirmed), Match(name, "some text\n"u8.ToArray()));

    [Theory]
    [InlineData("data.xyz")]
    [InlineData("noextension")]
    public void TextUnderAnUnknownNameStillMatches(string name) =>
        Assert.Equal(new Matched(TextFileViewer.ContentOnly), Match(name, "some text\n"u8.ToArray()));

    [Fact]
    public void ATextNameDoesNotMakeBinaryContentText() =>
        Assert.Equal(new NoMatch(), Match("notes.txt", [1, 2, 0, 4]));

    [Fact]
    public void AByteOrderMarkConfirmsText() =>
        Assert.Equal(new Matched(TextFileViewer.Confirmed), Match("data.xyz", [.. Encoding.UTF8.Preamble, .. "x"u8]));

    private object? Match(string name, byte[] head) => _viewer.Match(new ViewerProbe(name, head.Length, head)).Value;
}

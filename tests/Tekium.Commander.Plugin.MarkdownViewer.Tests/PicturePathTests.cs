using Tekium.Commander.Abstractions;
using Xunit;

namespace Tekium.Commander.Plugin.MarkdownViewer.Tests;

/// <summary>Where a picture a document names is: beside it, never on the web (docs/adr/0051 §4).</summary>
public sealed class PicturePathTests
{
    [Theory]
    [InlineData("/docs/readme.md", "logo.png", "/docs/logo.png")]
    [InlineData("/docs/readme.md", "./img/logo.png", "/docs/img/logo.png")]
    [InlineData("/docs/guide/readme.md", "../assets/a.png", "/docs/assets/a.png")]
    [InlineData("/docs/readme.md", "my%20shot.png", "/docs/my shot.png")]
    [InlineData("/docs/readme.md", "logo.png?raw=true", "/docs/logo.png")]
    [InlineData("/docs/readme.md", "logo.png#dark", "/docs/logo.png")]
    [InlineData("/readme.md", "logo.png", "/logo.png")]
    [InlineData(@"C:\Users\me\docs\readme.md", "img/logo.png", @"C:\Users\me\docs\img\logo.png")]
    [InlineData(@"C:\Users\me\docs\readme.md", "../logo.png", @"C:\Users\me\logo.png")]
    public void ARelativePathIsBesideTheDocument(string document, string address, string expected) =>
        Assert.Equal(expected, PicturePath.Resolve(VfsPath.Local(document), address)?.Path);

    [Theory]
    [InlineData("https://example.com/a.png")]
    [InlineData("//cdn.example.com/a.png")]
    [InlineData("data:image/png;base64,AAAA")]
    [InlineData("/assets/a.png")]
    [InlineData(@"C:\a.png")]
    [InlineData("#anchor")]
    [InlineData("../../a.png")]
    [InlineData("")]
    public void TheWebAnAbsolutePathOrAboveTheRootIsNot(string address) =>
        Assert.Null(PicturePath.Resolve(VfsPath.Local("/docs/readme.md"), address));

    [Fact]
    public void InsideAnArchiveItStaysInside()
    {
        VfsPath inside = new VfsPath("zip", "/docs/readme.md") with { Container = new VfsContainer(VfsPath.Local("/tmp/a.zip")) };

        VfsPath? picture = PicturePath.Resolve(inside, "img/a.png");

        Assert.Equal("/docs/img/a.png", picture?.Path);
        Assert.Equal(inside.Container, picture?.Container);
    }
}

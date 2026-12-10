using Tekium.Commander.Core.Listing;
using Xunit;

namespace Tekium.Commander.Core.Tests.Listing;

/// <summary>Where a file name's extension starts: what the panel shows apart, sorts by and keeps after a number.</summary>
public sealed class FileNameExtensionTests
{
    [Theory]
    [InlineData("report.txt", 6)]
    [InlineData("archive.tar.gz", 7)]       // a compressed tar is one extension
    [InlineData("archive.TAR.BZ2", 7)]
    [InlineData("archive.tar.xz", 7)]
    [InlineData("archive.tar.zst", 7)]
    [InlineData("v1.2.tar.gz", 4)]
    [InlineData("photo.jpeg.gz", 10)]       // only tar joins: anything else compressed keeps its own last part
    [InlineData("tar.gz", 3)]               // "tar" is the name here, not part of the extension
    [InlineData(".tar.gz", 4)]              // a hidden file named ".tar": its extension is "gz"
    [InlineData("archive.tar", 7)]
    public void StartsAtTheDotBeforeIt(string name, int start) => Assert.Equal(start, FileNameExtension.Start(name));

    [Theory]
    [InlineData("README")]
    [InlineData(".bashrc")]                 // a leading dot only
    [InlineData("name.")]                   // a trailing dot
    [InlineData("archive.tar.")]
    [InlineData("")]
    public void NoExtensionIsMinusOne(string name) => Assert.Equal(-1, FileNameExtension.Start(name));

    /// <summary>A found files tab names each entry by its whole path (docs/adr/0060): only the last part has the extension.</summary>
    [Theory]
    [InlineData("/top/src/b.zip", 10)]
    [InlineData("/top/v1.2/archive.tar.gz", 17)]
    [InlineData(@"C:\work\v1.2\notes.txt", 18)]
    [InlineData("sftp://host.example/home/a.txt", 26)]
    public void InAPathOnlyTheLastPartCounts(string name, int start) => Assert.Equal(start, FileNameExtension.Start(name));

    [Theory]
    [InlineData("/top/v1.2/Makefile")]
    [InlineData("/top/v1.2/.bashrc")]
    [InlineData(@"C:\work\v1.2\README")]
    [InlineData("/top/v1.2/")]
    public void ADotInAFolderOfThePathIsNotAnExtension(string name) => Assert.Equal(-1, FileNameExtension.Start(name));

    [Theory]
    [InlineData("archive.tar.gz", "tar.gz")]
    [InlineData("report.txt", "txt")]
    [InlineData("README", "")]
    public void TheExtensionIsWhatFollowsTheDot(string name, string extension) =>
        Assert.Equal(extension, FileNameExtension.Of(name).ToString());
}

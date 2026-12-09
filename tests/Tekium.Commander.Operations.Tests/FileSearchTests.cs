using System.Collections.Concurrent;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Core.Search;
using Tekium.Commander.Operations.Search;
using Xunit;

namespace Tekium.Commander.Operations.Tests;

/// <summary>
/// Finding files (docs/adr/0059): by name and text, as deep as asked, on any file system, several folders at once;
/// links not followed, unreadable folders counted, never an exception for I/O.
/// </summary>
public sealed class FileSearchTests
{
    private static MemoryFileSystem Tree()
    {
        var fs = new MemoryFileSystem();
        fs.AddDirectory("/top");
        fs.AddFile("/top/readme.md", "hello world");
        fs.AddFile("/top/a.zip", "zip");
        fs.AddDirectory("/top/src");
        fs.AddFile("/top/src/Parser.cs", "class Parser { int version = 2; }");
        fs.AddFile("/top/src/ParserTests.cs", "class ParserTests { }");
        fs.AddDirectory("/top/src/deep");
        fs.AddFile("/top/src/deep/b.zip", "zip");
        fs.AddFile("/top/src/deep/Notes.txt", "the VERSION is here");
        fs.AddDirectory("/top/zip-folder");
        return fs;
    }

    private static async Task<(string[] Found, SearchProgress Progress)> SearchAsync(
        MemoryFileSystem fs, string names, ContentQuery? content = null, bool notContaining = false, int depth = -1, CancellationTokenSource? cancel = null)
    {
        NameMatcher matcher = Assert.IsType<NameMatcherReady>(NameMatcher.Create(names, regex: false).Value).Matcher;
        ContentMatcher? text = content is { } query ? Assert.IsType<ContentMatcherReady>(ContentMatcher.Create(query).Value).Matcher : null;
        var sink = new Collected();
        var progress = new SearchProgress();
        await FileSearch.RunAsync(fs, fs.Path("/top"), new SearchQuery(matcher, text, notContaining, depth), sink, progress,
            cancel?.Token ?? TestContext.Current.CancellationToken);
        string[] found = [.. sink.Paths.Select(path => path.Path).Order(StringComparer.Ordinal)];
        return (found, progress);
    }

    [Fact]
    public async Task NamesAreFoundAtEveryLevelFoldersToo()
    {
        (string[] found, SearchProgress progress) = await SearchAsync(Tree(), "*zip*");

        Assert.Equal(["/top/a.zip", "/top/src/deep/b.zip", "/top/zip-folder"], found);
        Assert.Equal(4, progress.Folders);
        Assert.Equal(6, progress.Files);
        Assert.Equal(0, progress.Unread);
    }

    [Theory]
    [InlineData(0, new[] { "/top/a.zip" })]
    [InlineData(1, new[] { "/top/a.zip" })]
    [InlineData(2, new[] { "/top/a.zip", "/top/src/deep/b.zip" })]
    public async Task DepthLimitsHowFarDownItGoes(int depth, string[] expected) =>
        Assert.Equal(expected, (await SearchAsync(Tree(), "*.zip", depth: depth)).Found);

    [Fact]
    public async Task TextNarrowsToTheFilesThatHoldItAndNotContainingToTheOthers()
    {
        var version = new ContentQuery("version", false, false, false, SearchEncodings.Utf8);

        Assert.Equal(["/top/src/Parser.cs", "/top/src/deep/Notes.txt"], (await SearchAsync(Tree(), "", version)).Found);
        Assert.Equal(["/top/src/ParserTests.cs"], (await SearchAsync(Tree(), "*.cs", version, notContaining: true)).Found);
    }

    [Fact]
    public async Task ExclusionsAreLeftOut() =>
        Assert.Equal(["/top/src/Parser.cs"], (await SearchAsync(Tree(), "*.cs | *Tests.cs")).Found);

    [Fact]
    public async Task ALinkIsNeitherFollowedNorEntered()
    {
        MemoryFileSystem fs = Tree();
        fs.AddLink("/top/src/loop", toDirectory: true, target: "/top");

        (string[] found, _) = await SearchAsync(fs, "*.zip");

        Assert.Equal(["/top/a.zip", "/top/src/deep/b.zip"], found);
    }

    [Fact]
    public async Task AFolderThatCannotBeReadIsCountedAndTheRestIsSearched()
    {
        MemoryFileSystem fs = Tree();
        fs.FailOn(MemoryOp.List, "/top/src", MemoryFault.Denied);

        (string[] found, SearchProgress progress) = await SearchAsync(fs, "*.zip");

        Assert.Equal(["/top/a.zip"], found);
        Assert.Equal(1, progress.Unread);
    }

    [Fact]
    public async Task AFileThatCannotBeReadIsCountedNotFound()
    {
        MemoryFileSystem fs = Tree();
        fs.FailOn(MemoryOp.OpenRead, "/top/src/Parser.cs", MemoryFault.Denied);

        (string[] found, SearchProgress progress) = await SearchAsync(fs, "*.cs", new ContentQuery("class", true, false, false, SearchEncodings.Utf8), notContaining: true);

        Assert.Empty(found);
        Assert.Equal(1, progress.Unread);
    }

    [Fact]
    public async Task ManyFoldersAreAllSearched()
    {
        var fs = new MemoryFileSystem();
        fs.AddDirectory("/top");
        for (int i = 0; i < 40; i++)
        {
            string folder = "/top/f" + i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            fs.AddDirectory(folder);
            fs.AddDirectory(folder + "/inner");
            fs.AddFile(folder + "/inner/hit.log", "x");
            fs.AddFile(folder + "/miss.txt", "x");
        }

        (string[] found, SearchProgress progress) = await SearchAsync(fs, "*.log");

        Assert.Equal(40, found.Length);
        Assert.Equal(81, progress.Folders);
    }

    [Fact]
    public async Task CancellingEndsTheSearchWithoutAnException()
    {
        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();

        (string[] found, _) = await SearchAsync(Tree(), "*", cancel: cancel);

        Assert.Empty(found);
    }

    private sealed class Collected : ISearchSink
    {
        public ConcurrentBag<VfsPath> Paths { get; } = [];

        public void Found(VfsPath path, bool isDirectory) => Paths.Add(path);
    }
}

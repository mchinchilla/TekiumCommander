using System.Collections.Concurrent;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Core.Search;
using Tekium.Commander.FileSystem;
using Tekium.Commander.Operations.Search;
using Xunit;

namespace Tekium.Commander.Operations.Tests;

/// <summary>
/// Find files on the real disk (docs/adr/0059): what the operating system reports for a link must keep the walk out
/// of it, or a link to a parent folder would never end.
/// </summary>
public sealed class FileSearchLocalDiskTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();

    [Fact]
    public async Task ALinkToAParentFolderIsFoundByNameButNeverEntered()
    {
        if (OperatingSystem.IsWindows())
        {
            return;   // creating links needs a privilege there
        }

        Directory.CreateDirectory(_folder.Combine("top/sub"));
        await File.WriteAllTextAsync(_folder.Combine("top/sub/a.txt"), "a", TestContext.Current.CancellationToken);
        Directory.CreateSymbolicLink(_folder.Combine("top/sub/loop"), _folder.Combine("top"));
        File.CreateSymbolicLink(_folder.Combine("top/link.txt"), _folder.Combine("top/sub/a.txt"));
        var provider = new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs(), DirectoryReaders.NamesForCurrentOs());
        NameMatcher all = Assert.IsType<NameMatcherReady>(NameMatcher.Create(string.Empty, regex: false).Value).Matcher;
        var found = new ConcurrentBag<string>();
        var progress = new SearchProgress();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(20));

        await FileSearch.RunAsync(provider, VfsPath.Local(_folder.Combine("top")), new SearchQuery(all, null, false, -1),
            new Sink(found), progress, limit.Token);

        Assert.False(limit.IsCancellationRequested, "the walk went round the link");
        Assert.Equal(["a.txt", "link.txt", "loop", "sub"], found.Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal(2, progress.Folders);
    }

    public void Dispose() => _folder.Dispose();

    private sealed class Sink(ConcurrentBag<string> found) : ISearchSink
    {
        public void Found(VfsPath path, bool isDirectory) => found.Add(path.Path);
    }
}

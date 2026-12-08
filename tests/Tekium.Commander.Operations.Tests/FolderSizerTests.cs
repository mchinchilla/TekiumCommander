using Xunit;

namespace Tekium.Commander.Operations.Tests;

/// <summary>A folder's size, as Space shows it (docs/adr/0057): every file under it, links never followed.</summary>
public sealed class FolderSizerTests
{
    private static MemoryFileSystem Tree()
    {
        var fs = new MemoryFileSystem();
        fs.AddDirectory("/top");
        fs.AddFile("/top/a.txt", "12345");
        fs.AddDirectory("/top/sub");
        fs.AddFile("/top/sub/b.txt", "123");
        fs.AddDirectory("/top/sub/deeper");
        fs.AddFile("/top/sub/deeper/c.txt", "1234567");
        fs.AddDirectory("/top/empty");
        return fs;
    }

    [Fact]
    public async Task EveryFileUnderTheFolderIsCounted()
    {
        MemoryFileSystem fs = Tree();

        FolderSize size = Assert.IsType<FolderSize>((await FolderSizer.MeasureAsync(fs, fs.Path("/top"), TestContext.Current.CancellationToken)).Value);

        Assert.Equal(new FolderSize(Bytes: 15, Files: 3, Folders: 3, Unread: 0), size);
        Assert.True(size.IsComplete);
    }

    [Fact]
    public async Task ALinkIsNotFollowedNorCounted()
    {
        MemoryFileSystem fs = Tree();
        fs.AddLink("/top/loop", toDirectory: true, target: "/top");
        fs.AddLink("/top/file-link", toDirectory: false, target: "/top/a.txt");

        FolderSize size = Assert.IsType<FolderSize>((await FolderSizer.MeasureAsync(fs, fs.Path("/top"), TestContext.Current.CancellationToken)).Value);

        Assert.Equal(15, size.Bytes);
        Assert.Equal(3, size.Files);
    }

    [Fact]
    public async Task AFolderThatCannotBeReadIsCountedAsUnreadAndTheRestStays()
    {
        MemoryFileSystem fs = Tree();
        fs.FailOn(MemoryOp.List, "/top/sub", MemoryFault.Denied);

        FolderSize size = Assert.IsType<FolderSize>((await FolderSizer.MeasureAsync(fs, fs.Path("/top"), TestContext.Current.CancellationToken)).Value);

        Assert.Equal(new FolderSize(Bytes: 5, Files: 1, Folders: 2, Unread: 1), size);
        Assert.False(size.IsComplete);
    }

    [Fact]
    public async Task CancellingIsAnAnswerNotAnException()
    {
        MemoryFileSystem fs = Tree();
        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();

        Assert.IsType<FolderSizeCancelled>((await FolderSizer.MeasureAsync(fs, fs.Path("/top"), cancel.Token)).Value);
    }

    [Fact]
    public async Task CancellingMidwayStopsListing()
    {
        MemoryFileSystem fs = Tree();
        using var cancel = new CancellationTokenSource();
        fs.BeforeCall = call =>
        {
            if (call == "list /top/sub")
            {
                cancel.Cancel();
            }
        };

        Assert.IsType<FolderSizeCancelled>((await FolderSizer.MeasureAsync(fs, fs.Path("/top"), cancel.Token)).Value);
        Assert.DoesNotContain("list /top/sub/deeper", fs.Calls);
    }
}

using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Watching;
using Xunit;

namespace Tekium.Commander.FileSystem.Tests;

/// <summary>The real OS watcher (docs/adr/0054): FSEvents, inotify or ReadDirectoryChangesW.</summary>
public sealed class LocalDirectoryWatchTests
{
    /// <summary>Generous: the OS reports within tens of ms, but CI machines stall.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private readonly LocalFileSystemProvider _provider = new(DirectoryReaders.ForCurrentOs());

    [Fact]
    public async Task AFileDeletedFromOutsideIsReported()
    {
        using var temp = new TempDirectory();
        string doomed = temp.File("doomed.txt");
        var notices = new Notices();
        using IDisposable watch = Watch(temp.Path, notices);
        await notices.SettleAsync();

        File.Delete(doomed);

        await notices.WaitForMoreAsync();
    }

    [Fact]
    public async Task AFileCreatedIsReported()
    {
        using var temp = new TempDirectory();
        var notices = new Notices();
        using IDisposable watch = Watch(temp.Path, notices);
        await notices.SettleAsync();

        temp.File("new.txt");

        await notices.WaitForMoreAsync();
    }

    [Fact]
    public async Task AFileThatGrowsIsReported()
    {
        using var temp = new TempDirectory();
        string log = temp.File("log.txt", 10);
        var notices = new Notices();
        using IDisposable watch = Watch(temp.Path, notices);
        await notices.SettleAsync();

        await File.AppendAllTextAsync(log, "more", TestContext.Current.CancellationToken);

        await notices.WaitForMoreAsync();
    }

    [Fact]
    public async Task TheWatchedFolderDeletedIsReported()
    {
        using var temp = new TempDirectory();
        string folder = temp.Directory("watched");
        var notices = new Notices();
        using IDisposable watch = Watch(folder, notices);
        await notices.SettleAsync();

        Directory.Delete(folder);

        await notices.WaitForMoreAsync();
    }

    [Fact]
    public async Task ChangesInsideASubfolderAreNotReported()
    {
        using var temp = new TempDirectory();
        string sub = temp.Directory("sub");
        var notices = new Notices();
        using IDisposable watch = Watch(temp.Path, notices);
        await notices.SettleAsync();

        // The subfolder's own time changes, which is a row the panel shows; what is inside it is not.
        await File.WriteAllTextAsync(Path.Combine(sub, "deep.txt"), "x", TestContext.Current.CancellationToken);
        await notices.SettleAsync();
        int after = notices.Count;
        await File.WriteAllTextAsync(Path.Combine(sub, "deep.txt"), "xyz", TestContext.Current.CancellationToken);
        await Task.Delay(TimeSpan.FromMilliseconds(500), TestContext.Current.CancellationToken);

        Assert.Equal(after, notices.Count);
    }

    [Fact]
    public async Task NothingIsReportedAfterDispose()
    {
        using var temp = new TempDirectory();
        var notices = new Notices();
        IDisposable watch = Watch(temp.Path, notices);
        await notices.SettleAsync();

        watch.Dispose();
        int before = notices.Count;
        temp.File("late.txt");
        await Task.Delay(TimeSpan.FromMilliseconds(500), TestContext.Current.CancellationToken);

        Assert.Equal(before, notices.Count);
    }

    [Fact]
    public void AMissingFolderIsNotFound()
    {
        using var temp = new TempDirectory();
        VfsPath missing = VfsPath.Local(Path.Combine(temp.Path, "missing"));

        WatchResult result = _provider.Watch(missing, static () => { });

        Assert.Equal(new NotFound(missing), result.Value);
    }

    [Fact]
    public void AFileIsNotFoundAsAFolder()
    {
        using var temp = new TempDirectory();
        VfsPath file = VfsPath.Local(temp.File("plain.txt"));

        WatchResult result = _provider.Watch(file, static () => { });

        Assert.Equal(new NotFound(file), result.Value);
    }

    private IDisposable Watch(string directory, Notices notices) =>
        Assert.IsType<DirectoryWatched>(_provider.Watch(VfsPath.Local(directory), notices.Add).Value).Watch;

    /// <summary>Counts notices from the OS thread.</summary>
    private sealed class Notices
    {
        private int _count;

        public int Count => Volatile.Read(ref _count);

        public void Add() => Interlocked.Increment(ref _count);

        /// <summary>
        /// FSEvents may replay what happened just before the watch started: wait until the count stops moving, so a
        /// test sees only what it does next.
        /// </summary>
        public async Task SettleAsync()
        {
            int seen;
            do
            {
                seen = Count;
                await Task.Delay(TimeSpan.FromMilliseconds(300), TestContext.Current.CancellationToken);
            }
            while (Count != seen);
        }

        public async Task WaitForMoreAsync()
        {
            int before = Count;
            DateTime giveUp = DateTime.UtcNow + Patience;
            while (Count == before)
            {
                Assert.True(DateTime.UtcNow < giveUp, "No notice from the OS watcher.");
                await Task.Delay(TimeSpan.FromMilliseconds(10), TestContext.Current.CancellationToken);
            }
        }
    }
}

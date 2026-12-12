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
        int seen = notices.Count;

        File.Delete(doomed);

        await notices.WaitForMoreAsync(seen);
    }

    [Fact]
    public async Task AFileCreatedIsReported()
    {
        using var temp = new TempDirectory();
        var notices = new Notices();
        using IDisposable watch = Watch(temp.Path, notices);
        await notices.SettleAsync();
        int seen = notices.Count;

        temp.File("new.txt");

        await notices.WaitForMoreAsync(seen);
    }

    [Fact]
    public async Task AFileThatGrowsIsReported()
    {
        // Windows reports a new size only when its cache writes it to the disk: late, or not within any fixed wait.
        Assert.SkipWhen(OperatingSystem.IsWindows(), "ReadDirectoryChangesW reports size changes only after the cache is flushed (docs/adr/0054).");
        using var temp = new TempDirectory();
        string log = temp.File("log.txt", 10);
        var notices = new Notices();
        using IDisposable watch = Watch(temp.Path, notices);
        await notices.SettleAsync();
        int seen = notices.Count;

        await File.AppendAllTextAsync(log, "more", TestContext.Current.CancellationToken);

        await notices.WaitForMoreAsync(seen);
    }

    [Fact]
    public async Task TheWatchedFolderDeletedIsReported()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "ReadDirectoryChangesW says nothing when the watched folder itself is deleted (docs/adr/0054).");
        using var temp = new TempDirectory();
        string folder = temp.Directory("watched");
        var notices = new Notices();
        using IDisposable watch = Watch(folder, notices);
        await notices.SettleAsync();
        int seen = notices.Count;

        Directory.Delete(folder);

        await notices.WaitForMoreAsync(seen);
    }

    [Fact]
    public async Task ChangesInsideASubfolderAreNotReported()
    {
        // Windows reports the subfolder's own time when something inside it is written: one harmless listing more.
        Assert.SkipWhen(OperatingSystem.IsWindows(), "ReadDirectoryChangesW reports a subfolder whose content was written (docs/adr/0054).");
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

        /// <summary>
        /// Waits for a notice beyond <paramref name="seen"/>, the count read before the test acted: read after, a notice
        /// that arrives while the action is still being awaited would be counted as already there, and the wait would
        /// be for a second one that never comes.
        /// </summary>
        public async Task WaitForMoreAsync(int seen)
        {
            DateTime giveUp = DateTime.UtcNow + Patience;
            while (Count == seen)
            {
                Assert.True(DateTime.UtcNow < giveUp, "No notice from the OS watcher.");
                await Task.Delay(TimeSpan.FromMilliseconds(10), TestContext.Current.CancellationToken);
            }
        }
    }
}

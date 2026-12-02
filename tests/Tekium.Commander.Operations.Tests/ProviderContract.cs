using System.Text;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;
using Xunit;

namespace Tekium.Commander.Operations.Tests;

/// <summary>
/// What every writable provider must do (docs/adr/0013), checked once and run against each provider: the engine's
/// guarantees rest on these, so the in-memory model and the real disk must agree on them.
/// </summary>
public abstract class ProviderContract
{
    private protected abstract IWritableFileSystemProvider Provider { get; }

    private protected abstract VfsPath At(string relative);

    private protected abstract void LinkToFolder(string relative, string targetRelative);

    private protected static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task CreateNeverReplaces()
    {
        await WriteAsync("a.txt", "first");

        CreateFileResult again = await Provider.CreateFileAsync(At("a.txt"), Token);

        Assert.IsType<AlreadyExists>(again.Value);
        Assert.Equal("first", await ReadAsync("a.txt"));
    }

    [Fact]
    public async Task CreateInAMissingFolderIsNotFound() =>
        Assert.IsType<NotFound>((await Provider.CreateFileAsync(At("missing/a.txt"), Token)).Value);

    [Fact]
    public async Task RenameWithoutReplaceRefusesATakenName()
    {
        await WriteAsync("a.txt", "a");
        await WriteAsync("b.txt", "b");

        RenameResult renamed = await Provider.RenameAsync(At("a.txt"), At("b.txt"), RenameMode.NoReplace, Token);

        Assert.IsType<AlreadyExists>(renamed.Value);
        Assert.Equal(("a", "b"), (await ReadAsync("a.txt"), await ReadAsync("b.txt")));
    }

    [Fact]
    public async Task RenameWithReplaceReplacesAFile()
    {
        await WriteAsync("a.txt", "a");
        await WriteAsync("b.txt", "b");

        RenameResult renamed = await Provider.RenameAsync(At("a.txt"), At("b.txt"), RenameMode.Replace, Token);

        Assert.IsType<Renamed>(renamed.Value);
        Assert.Equal("a", await ReadAsync("b.txt"));
        Assert.IsType<NotFound>((await Provider.StatAsync(At("a.txt"), Token)).Value);
    }

    [Fact]
    public async Task RenameWithReplaceNeverReplacesAFolder()
    {
        await WriteAsync("a.txt", "a");
        Assert.IsType<DirectoryCreated>((await Provider.CreateDirectoryAsync(At("d"), Token)).Value);

        RenameResult renamed = await Provider.RenameAsync(At("a.txt"), At("d"), RenameMode.Replace, Token);

        Assert.IsType<AlreadyExists>(renamed.Value);
        Assert.Equal(FileEntryKind.Directory, (await StatAsync("d")).Kind);
    }

    [Fact]
    public async Task DeletingAFolderWithContentIsNotEmpty()
    {
        await Provider.CreateDirectoryAsync(At("d"), Token);
        await WriteAsync("d/a.txt", "a");

        Assert.IsType<NotEmpty>((await Provider.DeleteAsync(At("d"), Token)).Value);
        Assert.Equal("a", await ReadAsync("d/a.txt"));
    }

    [Fact]
    public async Task StatAndDeleteDoNotFollowLinks()
    {
        await Provider.CreateDirectoryAsync(At("real"), Token);
        await WriteAsync("real/keep.txt", "keep");
        LinkToFolder("link", "real");

        Assert.Equal(FileEntryKind.SymbolicLink, (await StatAsync("link")).Kind);
        Assert.IsType<Deleted>((await Provider.DeleteAsync(At("link"), Token)).Value);
        Assert.Equal("keep", await ReadAsync("real/keep.txt"));
    }

    [Fact]
    public async Task ResolveFollowsLinksAlongThePath()
    {
        await Provider.CreateDirectoryAsync(At("real"), Token);
        await Provider.CreateDirectoryAsync(At("real/inner"), Token);
        LinkToFolder("link", "real");

        ResolveResult resolved = await Provider.ResolveAsync(At("link/inner"), Token);
        ResolveResult plain = await Provider.ResolveAsync(At("real/inner"), Token);

        // Compared by identity: the temp folder itself may sit behind a link (/var -> /private/var on macOS).
        VfsPath real = Assert.IsType<Resolved>(resolved.Value).Path;
        Assert.NotEqual(At("link/inner"), real);
        Assert.Equal((await StatPathAsync(Assert.IsType<Resolved>(plain.Value).Path)).Identity, (await StatPathAsync(real)).Identity);
    }

    [Fact]
    public async Task TrashTakesAFolderWholeAndRestorePutsItBack()
    {
        var trash = Assert.IsAssignableFrom<ITrashFileSystemProvider>(Provider);
        await Provider.CreateDirectoryAsync(At("d"), Token);
        await Provider.CreateDirectoryAsync(At("d/sub"), Token);
        await WriteAsync("d/sub/a.txt", "a");

        TrashedEntry trashed = Assert.IsType<Trashed>((await trash.TrashAsync(At("d"), Token)).Value).Entry;

        Assert.IsType<NotFound>((await Provider.StatAsync(At("d"), Token)).Value);
        Assert.Equal(At("d"), trashed.Original);
        Assert.IsType<Restored>((await trash.RestoreAsync(trashed, Token)).Value);
        Assert.Equal("a", await ReadAsync("d/sub/a.txt"));
    }

    [Fact]
    public async Task RestoreNeverReplacesWhatTookThePlace()
    {
        var trash = Assert.IsAssignableFrom<ITrashFileSystemProvider>(Provider);
        await WriteAsync("a.txt", "old");
        TrashedEntry trashed = Assert.IsType<Trashed>((await trash.TrashAsync(At("a.txt"), Token)).Value).Entry;
        await WriteAsync("a.txt", "new");

        RestoreResult restored = await trash.RestoreAsync(trashed, Token);

        Assert.IsType<AlreadyExists>(restored.Value);
        Assert.Equal("new", await ReadAsync("a.txt"));
        await Provider.DeleteAsync(At("a.txt"), Token);
        Assert.IsType<Restored>((await trash.RestoreAsync(trashed, Token)).Value);   // leaves the real trash as it was
        Assert.Equal("old", await ReadAsync("a.txt"));
    }

    [Fact]
    public async Task TrashingALinkTakesTheLinkNotWhatItPointsTo()
    {
        var trash = Assert.IsAssignableFrom<ITrashFileSystemProvider>(Provider);
        await Provider.CreateDirectoryAsync(At("real"), Token);
        await WriteAsync("real/keep.txt", "keep");
        LinkToFolder("link", "real");

        TrashedEntry trashed = Assert.IsType<Trashed>((await trash.TrashAsync(At("link"), Token)).Value).Entry;

        Assert.Equal("keep", await ReadAsync("real/keep.txt"));
        Assert.IsType<NotFound>((await Provider.StatAsync(At("link"), Token)).Value);
        Assert.IsType<Restored>((await trash.RestoreAsync(trashed, Token)).Value);
        Assert.Equal(FileEntryKind.SymbolicLink, (await StatAsync("link")).Kind);
    }

    [Fact]
    public async Task TwoEntriesWithTheSameNameAreBothTrashedAndRestored()
    {
        var trash = Assert.IsAssignableFrom<ITrashFileSystemProvider>(Provider);
        await Provider.CreateDirectoryAsync(At("a"), Token);
        await Provider.CreateDirectoryAsync(At("b"), Token);
        await WriteAsync("a/x.txt", "from a");
        await WriteAsync("b/x.txt", "from b");

        TrashedEntry first = Assert.IsType<Trashed>((await trash.TrashAsync(At("a/x.txt"), Token)).Value).Entry;
        TrashedEntry second = Assert.IsType<Trashed>((await trash.TrashAsync(At("b/x.txt"), Token)).Value).Entry;

        Assert.NotEqual(first.Token, second.Token);
        Assert.IsType<Restored>((await trash.RestoreAsync(second, Token)).Value);
        Assert.IsType<Restored>((await trash.RestoreAsync(first, Token)).Value);
        Assert.Equal(("from a", "from b"), (await ReadAsync("a/x.txt"), await ReadAsync("b/x.txt")));
    }

    [Fact]
    public async Task TrashingWhatIsNotThereIsNotFound() =>
        Assert.IsType<NotFound>((await Assert.IsAssignableFrom<ITrashFileSystemProvider>(Provider).TrashAsync(At("missing"), Token)).Value);

    [Fact]
    public async Task CommitAppliesTheSourceTimeAndMode()
    {
        long time = new DateTime(2024, 5, 6, 7, 8, 9, DateTimeKind.Utc).Ticks;
        var source = new EntrySnapshot(At("x"), FileEntryKind.File, FileEntryAttributes.None, 1, time, 0b110_100_000, null);

        await WriteAsync("a.txt", "a", source);

        EntrySnapshot written = await StatAsync("a.txt");
        Assert.Equal(time, written.LastWriteUtcTicks);
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(0b110_100_000, written.UnixMode);
        }
    }

    [Fact]
    public async Task OpeningAFolderToReadIsNotAFile()
    {
        await Provider.CreateDirectoryAsync(At("d"), Token);

        Assert.IsType<NotAFile>((await Provider.OpenReadAsync(At("d"), Token)).Value);
    }

    [Fact]
    public async Task CreatingAnExistingFolderIsAlreadyExists()
    {
        await Provider.CreateDirectoryAsync(At("d"), Token);

        Assert.IsType<AlreadyExists>((await Provider.CreateDirectoryAsync(At("d"), Token)).Value);
    }

    private protected async Task WriteAsync(string relative, string content, EntrySnapshot? source = null)
    {
        CreateFileResult created = await Provider.CreateFileAsync(At(relative), Token);
        IWriteHandle writer = Assert.IsType<FileCreated>(created.Value).Handle;
        await using (writer.ConfigureAwait(false))
        {
            Assert.IsType<Written>((await writer.WriteAsync(Encoding.UTF8.GetBytes(content), Token)).Value);
            EntrySnapshot from = source ?? new EntrySnapshot(At(relative), FileEntryKind.File, FileEntryAttributes.None, content.Length, DateTime.UtcNow.Ticks, 0b110_100_100, null);
            Assert.IsType<Committed>((await writer.CommitAsync(from, Token)).Value);
        }
    }

    private protected async Task<string> ReadAsync(string relative)
    {
        OpenReadResult opened = await Provider.OpenReadAsync(At(relative), Token);
        IReadHandle reader = Assert.IsType<Opened>(opened.Value).Handle;
        await using (reader.ConfigureAwait(false))
        {
            byte[] buffer = new byte[64 * 1024];
            int count = Assert.IsType<BytesRead>((await reader.ReadAsync(buffer, Token)).Value).Count;
            return Encoding.UTF8.GetString(buffer, 0, count);
        }
    }

    private protected Task<EntrySnapshot> StatAsync(string relative) => StatPathAsync(At(relative));

    private protected async Task<EntrySnapshot> StatPathAsync(VfsPath path) =>
        Assert.IsType<Found>((await Provider.StatAsync(path, Token)).Value).Entry;
}

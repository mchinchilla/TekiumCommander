using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;
using Xunit;

namespace Tekium.Commander.Operations.Tests;

/// <summary>The contract's trash part, for providers that have one: the local disk does, a server does not.</summary>
public abstract class TrashProviderContract : ProviderContract
{
    [Fact]
    public async Task TrashTakesAFolderWholeAndRestorePutsItBack()
    {
        Assert.SkipWhen(NoTrash is not null, NoTrash ?? "");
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
        Assert.SkipWhen(NoTrash is not null, NoTrash ?? "");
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
        Assert.SkipWhen(NoTrash is not null, NoTrash ?? "");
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
        Assert.SkipWhen(NoTrash is not null, NoTrash ?? "");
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
    public async Task TrashingWhatIsNotThereIsNotFound()
    {
        Assert.SkipWhen(NoTrash is not null, NoTrash ?? "");
        Assert.IsType<NotFound>((await Assert.IsAssignableFrom<ITrashFileSystemProvider>(Provider).TrashAsync(At("missing"), Token)).Value);
    }

    /// <summary>Why this provider has no trash on this OS, or null when it has one.</summary>
    private protected virtual string? NoTrash => null;
}

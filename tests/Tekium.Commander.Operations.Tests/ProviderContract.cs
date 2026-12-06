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

    private protected abstract void LinkToFile(string relative, string targetRelative);

    private protected static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task CreateNeverReplaces()
    {
        await WriteAsync("a.txt", "first");

        CreateFileResult again = await Provider.CreateFileAsync(At("a.txt"), Token);

        Assert.IsType<AlreadyExists>(again.Value);
        Assert.Equal("first", await ReadAsync("a.txt"));
    }

    /// <summary>
    /// Creating at a name taken by a link to nothing never creates what the link points to: the link stays a link, and
    /// its target stays missing, whether the refusal comes at create or at commit (docs/adr/0023 §8).
    /// </summary>
    [Fact]
    public async Task CreateAtALinkToNothingNeverCreatesItsTarget()
    {
        LinkToFile("dangling", "missing");

        CreateFileResult created = await Provider.CreateFileAsync(At("dangling"), Token);
        if (created.Value is FileCreated { Handle: var writer })
        {
            await using (writer.ConfigureAwait(false))
            {
                await writer.WriteAsync("x"u8.ToArray(), Token);
                var source = new EntrySnapshot(At("dangling"), FileEntryKind.File, FileEntryAttributes.None, 1, DateTime.UtcNow.Ticks, null, null);
                Assert.IsNotType<Committed>((await writer.CommitAsync(source, Token)).Value);
            }
        }

        Assert.Equal(FileEntryKind.SymbolicLink, (await StatAsync("dangling")).Kind);
        Assert.IsType<NotFound>((await Provider.StatAsync(At("missing"), Token)).Value);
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

    /// <summary>
    /// Shift+F6 (docs/adr/0053): a rename that changes only the case of a name renames, also where names are
    /// compared without case (macOS and Windows disks), where the new name is "taken" by the entry itself.
    /// </summary>
    [Fact]
    public async Task RenameWithoutReplaceChangesOnlyTheCase()
    {
        await Provider.CreateDirectoryAsync(At("c"), Token);
        await WriteAsync("c/case.txt", "a");

        RenameResult renamed = await Provider.RenameAsync(At("c/case.txt"), At("c/CASE.txt"), RenameMode.NoReplace, Token);

        // Listed, compared ordinally: where names ignore case, reading "CASE.txt" works even if nothing was renamed.
        Assert.IsType<Renamed>(renamed.Value);
        using DirectoryListing listing = Assert.IsType<Listed>((await Provider.ListAsync(At("c"), Token)).Value).Listing;
        var names = new List<string>();
        for (int i = 0; i < listing.Count; i++)
        {
            names.Add(listing.GetName(i));
        }

        Assert.Contains("CASE.txt", names);
        Assert.DoesNotContain("case.txt", names);
    }

    /// <summary>
    /// A link to nothing takes its name: a rename that never replaces refuses it, and says so. The engine relies on it
    /// when its cheap check before copying (resolve) cannot see the link (docs/adr/0023 §6).
    /// </summary>
    [Fact]
    public async Task RenameWithoutReplaceRefusesALinkToNothing()
    {
        await WriteAsync("a.txt", "a");
        LinkToFile("dangling", "missing");

        RenameResult renamed = await Provider.RenameAsync(At("a.txt"), At("dangling"), RenameMode.NoReplace, Token);

        Assert.IsType<AlreadyExists>(renamed.Value);
        Assert.Equal("a", await ReadAsync("a.txt"));
        Assert.Equal(FileEntryKind.SymbolicLink, (await StatAsync("dangling")).Kind);
    }

    /// <summary>Resolving a name that leads nowhere, missing or a link to nothing, is not found: never an error.</summary>
    [Fact]
    public async Task ResolvingANameThatLeadsNowhereIsNotFound()
    {
        LinkToFile("dangling", "missing");

        Assert.IsType<NotFound>((await Provider.ResolveAsync(At("missing"), Token)).Value);
        Assert.IsType<NotFound>((await Provider.ResolveAsync(At("dangling"), Token)).Value);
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
    public async Task DeletingALinkToAFileKeepsTheFile()
    {
        await WriteAsync("target.txt", "keep");
        LinkToFile("link", "target.txt");

        Assert.Equal(FileEntryKind.SymbolicLink, (await StatAsync("link")).Kind);
        Assert.IsType<Deleted>((await Provider.DeleteAsync(At("link"), Token)).Value);
        Assert.IsType<NotFound>((await Provider.StatAsync(At("link"), Token)).Value);
        Assert.Equal("keep", await ReadAsync("target.txt"));
    }

    [Fact]
    public async Task RenamingALinkMovesTheLinkNotTheFile()
    {
        await WriteAsync("target.txt", "keep");
        LinkToFile("link", "target.txt");

        Assert.IsType<Renamed>((await Provider.RenameAsync(At("link"), At("moved"), RenameMode.NoReplace, Token)).Value);

        Assert.Equal(FileEntryKind.SymbolicLink, (await StatAsync("moved")).Kind);
        Assert.Equal("keep", await ReadAsync("target.txt"));
    }

    [Fact]
    public async Task ReplacingALinkReplacesTheLinkNotTheFile()
    {
        await WriteAsync("target.txt", "keep");
        await WriteAsync("new.txt", "new");
        LinkToFile("link", "target.txt");

        Assert.IsType<Renamed>((await Provider.RenameAsync(At("new.txt"), At("link"), RenameMode.Replace, Token)).Value);

        Assert.Equal(FileEntryKind.File, (await StatAsync("link")).Kind);
        Assert.Equal(("new", "keep"), (await ReadAsync("link"), await ReadAsync("target.txt")));
    }

    [Fact]
    public async Task ALinkToNothingIsSeenListedAndDeletedAsALink()
    {
        await Provider.CreateDirectoryAsync(At("d"), Token);
        LinkToFile("d/dangling", "missing");

        Assert.Equal(FileEntryKind.SymbolicLink, (await StatAsync("d/dangling")).Kind);
        using (DirectoryListing listing = Assert.IsType<Listed>((await Provider.ListAsync(At("d"), Token)).Value).Listing)
        {
            Assert.Equal(1, listing.Count);
            Assert.Equal(FileEntryKind.SymbolicLink, listing[0].Kind);
        }

        Assert.IsType<Deleted>((await Provider.DeleteAsync(At("d/dangling"), Token)).Value);
        Assert.IsType<NotFound>((await Provider.StatAsync(At("d/dangling"), Token)).Value);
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

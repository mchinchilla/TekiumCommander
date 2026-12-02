using System.Globalization;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Core.Transfers;
using Tekium.Commander.FileSystem;
using Tekium.Commander.FileSystem.Files;
using Xunit;

namespace Tekium.Commander.Operations.Tests;

/// <summary>The engine's guarantees on the real disk, through the local provider (docs/adr/0013).</summary>
public sealed class LocalDiskTests : IDisposable
{
    private static readonly DateTime Old = new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime New = new(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private readonly TemporaryFolder _folder = new();
    private readonly Engine _engine;

    public LocalDiskTests()
    {
        // Linux: the home trash goes inside the temp folder. macOS: the real trash, always put back.
        Func<ILocalFiles, ILocalTrash>? trash = OperatingSystem.IsLinux()
            ? files => new FreedesktopTrash(files, _folder.Combine(".home-trash"))
            : null;
        _engine = new Engine(new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs(), trash: trash));
    }

    [Fact]
    public async Task BulkCopyWithConflictsLosesNoFile()
    {
        var expected = new Dictionary<string, string>();
        for (int i = 0; i < 60; i++)
        {
            string name = string.Create(CultureInfo.InvariantCulture, $"f{i:00}.txt");
            string relative = i % 3 == 0 ? "deep/er/" + name : i % 3 == 1 ? "deep/" + name : name;
            DateTime sourceTime = i % 2 == 0 ? New : Old;
            Write("src/" + relative, "source " + name, sourceTime);
            expected["dst/" + relative] = "source " + name;
            if (i % 4 == 0)
            {
                DateTime targetTime = sourceTime == New ? Old : New;
                Write("dst/" + relative, "target " + name, targetTime);
                expected["dst/" + relative] = targetTime < sourceTime ? "source " + name : "target " + name;
            }
        }

        Write("dst/only-here.txt", "mine", New);
        expected["dst/only-here.txt"] = "mine";
        string[] sourceBefore = Tree("src");
        _engine.Observer.Answer(ConflictAction.OverwriteOlder, forAll: true);

        VfsPath[] sources = [Path("src/deep"), .. Directory.GetFiles(_folder.Combine("src")).Select(VfsPath.Local)];
        OperationReport report = await _engine.RunAsync(new CopyRequest(sources, Path("dst")));

        Assert.Equal(OperationEnd.Completed, report.End);
        Assert.Empty(report.Failed);
        Assert.Single(_engine.Observer.Asked);
        foreach ((string target, string content) in expected)
        {
            Assert.Equal(content, await File.ReadAllTextAsync(_folder.Combine(target), TestContext.Current.CancellationToken));
        }

        Assert.Equal(sourceBefore, Tree("src"));
        Assert.DoesNotContain(Tree(""), p => p.Contains(".tekium-", StringComparison.Ordinal));
        Assert.Equal(60, report.Done + report.Skipped.Count);
        Assert.Equal(File.GetLastWriteTimeUtc(_folder.Combine("src/f02.txt")), File.GetLastWriteTimeUtc(_folder.Combine("dst/f02.txt")));
    }

    [Fact]
    public async Task ALinkInsideTheSourceIsSkippedNotFollowed()
    {
        Write("outside/secret.txt", "secret", New);
        Write("src/a.txt", "a", New);
        Directory.CreateSymbolicLink(_folder.Combine("src/link"), _folder.Combine("outside"));
        Directory.CreateDirectory(_folder.Combine("dst"));

        OperationReport report = await _engine.RunAsync(new CopyRequest([Path("src")], Path("dst")));

        Assert.Equal("a", await File.ReadAllTextAsync(_folder.Combine("dst/src/a.txt"), TestContext.Current.CancellationToken));
        Assert.False(System.IO.Path.Exists(_folder.Combine("dst/src/link")));
        Assert.Contains(report.Skipped, s => s.Reason == SkipReason.Link);
    }

    [Fact]
    public async Task CopyingIntoItsOwnSubtreeThroughALinkIsRefused()
    {
        Write("src/a.txt", "a", New);
        Directory.CreateDirectory(_folder.Combine("src/inner"));
        Directory.CreateSymbolicLink(_folder.Combine("alias"), _folder.Combine("src/inner"));

        OperationReport report = await _engine.RunAsync(new CopyRequest([Path("src")], Path("alias")));

        Assert.Contains(report.Skipped, s => s.Reason == SkipReason.IntoItself);
        Assert.Equal(["src", "src/a.txt", "src/inner"], Tree("src"));
    }

    [Fact]
    public async Task MoveThenUndoRestoresTheTree()
    {
        Write("src/a.txt", "a", Old);
        Write("src/sub/b.txt", "b", Old);
        Directory.CreateDirectory(_folder.Combine("dst"));
        string[] before = Tree("");

        OperationReport move = await _engine.RunAsync(new MoveRequest([Path("src")], Path("dst")));
        Assert.Equal("b", await File.ReadAllTextAsync(_folder.Combine("dst/src/sub/b.txt"), TestContext.Current.CancellationToken));
        Assert.False(Directory.Exists(_folder.Combine("src")));

        OperationReport undo = await _engine.RunAsync(new UndoRequest(move.Journal));

        Assert.Empty(undo.Failed);
        Assert.Equal(before, Tree(""));
    }

    /// <summary>
    /// Needs a folder on another device in <c>TEKIUM_SECOND_VOLUME</c> (a disk image on macOS, <c>/dev/shm</c> in the
    /// Linux container): the only real proof of the cross-device path, rename refused, then copy and delete.
    /// </summary>
    [Fact]
    public async Task MoveAcrossVolumesCopiesThenDeletesAndUndoes()
    {
        string? other = Environment.GetEnvironmentVariable("TEKIUM_SECOND_VOLUME");
        Assert.SkipWhen(string.IsNullOrEmpty(other), "TEKIUM_SECOND_VOLUME not set.");
        string far = System.IO.Path.Join(other, "tekium-far-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(far);
        try
        {
            Write("src/a.txt", "a", Old);
            Write("src/sub/b.txt", "b", New);
            string[] before = Tree("");

            OperationReport move = await _engine.RunAsync(new MoveRequest([Path("src")], VfsPath.Local(far)));

            Assert.Empty(move.Failed);
            Assert.False(Directory.Exists(_folder.Combine("src")));
            Assert.Equal("b", await File.ReadAllTextAsync(System.IO.Path.Join(far, "src", "sub", "b.txt"), TestContext.Current.CancellationToken));
            Assert.Equal(Old, File.GetLastWriteTimeUtc(System.IO.Path.Join(far, "src", "a.txt")));

            OperationReport undo = await _engine.RunAsync(new UndoRequest(move.Journal));

            Assert.Empty(undo.Failed);
            Assert.Equal(before, Tree(""));
            Assert.Empty(Directory.EnumerateFileSystemEntries(far));
        }
        finally
        {
            Directory.Delete(far, recursive: true);
        }
    }

    /// <summary>
    /// Needs a folder on a volume without atomic no-replace rename in <c>TEKIUM_NO_ATOMIC_RENAME_VOLUME</c> (FAT or exFAT
    /// on macOS). The reservation fallback must still never replace, and must leave nothing behind.
    /// </summary>
    [Fact]
    public async Task WithoutAtomicRenameNothingIsReplacedAndNothingIsLeftBehind()
    {
        string? volume = Environment.GetEnvironmentVariable("TEKIUM_NO_ATOMIC_RENAME_VOLUME");
        Assert.SkipWhen(string.IsNullOrEmpty(volume), "TEKIUM_NO_ATOMIC_RENAME_VOLUME not set.");
        CancellationToken token = TestContext.Current.CancellationToken;
        string root = System.IO.Path.Join(volume, "tekium-fat-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var provider = new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs());
            VfsPath At(string relative) => VfsPath.Local(System.IO.Path.Join(root, relative));
            await File.WriteAllTextAsync(System.IO.Path.Join(root, "a.txt"), "a", token);
            await File.WriteAllTextAsync(System.IO.Path.Join(root, "b.txt"), "b", token);
            Directory.CreateDirectory(System.IO.Path.Join(root, "d1", "inner"));
            Directory.CreateDirectory(System.IO.Path.Join(root, "d2"));

            Assert.IsType<AlreadyExists>((await provider.RenameAsync(At("a.txt"), At("b.txt"), RenameMode.NoReplace, token)).Value);
            Assert.Equal("b", await File.ReadAllTextAsync(System.IO.Path.Join(root, "b.txt"), token));
            Assert.IsType<Renamed>((await provider.RenameAsync(At("a.txt"), At("c.txt"), RenameMode.NoReplace, token)).Value);
            Assert.Equal("a", await File.ReadAllTextAsync(System.IO.Path.Join(root, "c.txt"), token));
            Assert.IsType<AlreadyExists>((await provider.RenameAsync(At("d1"), At("d2"), RenameMode.NoReplace, token)).Value);
            Assert.IsType<Renamed>((await provider.RenameAsync(At("d1"), At("d3"), RenameMode.NoReplace, token)).Value);
            Assert.True(Directory.Exists(System.IO.Path.Join(root, "d3", "inner")));

            // The engine onto that volume: conflicts resolved, every file placed, no temporary left.
            Write("src/x.txt", "new x", New);
            Write("src/y.txt", "new y", New);
            await File.WriteAllTextAsync(System.IO.Path.Join(root, "x.txt"), "old x", token);
            File.SetLastWriteTimeUtc(System.IO.Path.Join(root, "x.txt"), Old);
            _engine.Observer.Answer(ConflictAction.OverwriteOlder, forAll: true);

            OperationReport copy = await _engine.RunAsync(new CopyRequest([Path("src/x.txt"), Path("src/y.txt")], VfsPath.Local(root)));

            Assert.Empty(copy.Failed);
            Assert.Equal("new x", await File.ReadAllTextAsync(System.IO.Path.Join(root, "x.txt"), token));
            Assert.Equal("new y", await File.ReadAllTextAsync(System.IO.Path.Join(root, "y.txt"), token));
            Assert.Equal(
                ["b.txt", "c.txt", "d2", "d3", "x.txt", "y.txt"],
                Directory.EnumerateFileSystemEntries(root)
                    .Select(System.IO.Path.GetFileName)
                    .Where(n => !n!.StartsWith("._", StringComparison.Ordinal))   // AppleDouble files macOS adds on FAT
                    .Order(StringComparer.Ordinal));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task TrashThenUndoRestoresTheTree()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "No Windows trash yet (docs/adr/0013).");
        Write("d/a.txt", "a", Old);
        Write("d/sub/b.txt", "b", New);
        Write("e.txt", "e", Old);
        string[] before = Tree("").Where(p => !p.StartsWith(".home-trash", StringComparison.Ordinal)).ToArray();

        OperationReport trashed = await _engine.RunAsync(new DeleteRequest([Path("d"), Path("e.txt")], Permanent: false));

        Assert.Empty(trashed.Failed);
        Assert.False(Directory.Exists(_folder.Combine("d")));
        Assert.False(File.Exists(_folder.Combine("e.txt")));

        OperationReport undo = await _engine.RunAsync(new UndoRequest(trashed.Journal));

        Assert.Empty(undo.Failed);
        Assert.Equal(before, Tree("").Where(p => !p.StartsWith(".home-trash", StringComparison.Ordinal)));
        Assert.Equal(Old, File.GetLastWriteTimeUtc(_folder.Combine("d/a.txt")));
    }

    /// <summary>Linux, on another mount (<c>TEKIUM_SECOND_VOLUME</c>): that mount's own trash, as the spec says.</summary>
    [Fact]
    public async Task OnAnotherMountTheTrashIsThatMountsOwn()
    {
        string? other = Environment.GetEnvironmentVariable("TEKIUM_SECOND_VOLUME");
        Assert.SkipUnless(OperatingSystem.IsLinux() && !string.IsNullOrEmpty(other), "Linux with TEKIUM_SECOND_VOLUME.");
        CancellationToken token = TestContext.Current.CancellationToken;
        var trash = new FreedesktopTrash(LocalFiles.ForCurrentOs(), _folder.Combine(".home-trash"));
        string name = "tekium-trash-" + Guid.NewGuid().ToString("N") + " ñ.txt";
        string file = System.IO.Path.Join(other, name);
        await File.WriteAllTextAsync(file, "far", token);

        TrashResult result = await trash.TrashAsync(VfsPath.Local(file), token);

        TrashedEntry entry = Assert.IsType<Trashed>(result.Value).Entry;
        string expectedTrash = System.IO.Path.Join(other, ".Trash-" + Tekium.Commander.FileSystem.Interop.LibC.GetUserId().ToString(CultureInfo.InvariantCulture));
        Assert.Equal(System.IO.Path.Join(expectedTrash, "files", name), entry.Token);
        string info = await File.ReadAllTextAsync(System.IO.Path.Join(expectedTrash, "info", name + ".trashinfo"), token);
        Assert.StartsWith("[Trash Info]\nPath=" + Uri.EscapeDataString(name).Replace("%2F", "/", StringComparison.Ordinal) + "\nDeletionDate=", info, StringComparison.Ordinal);
        Assert.False(Directory.Exists(_folder.Combine(".home-trash/files")));   // never via the home trash: another device

        Assert.IsType<Restored>((await trash.RestoreAsync(entry, token)).Value);
        Assert.Equal("far", await File.ReadAllTextAsync(file, token));
        Assert.False(File.Exists(System.IO.Path.Join(expectedTrash, "info", name + ".trashinfo")));
        File.Delete(file);
    }

    /// <summary>
    /// The spec's safety check: a shared <c>$topdir/.Trash</c> is used only if it is a real folder with the sticky bit;
    /// otherwise anyone could read what others trash, and the per-user <c>.Trash-$uid</c> is used instead.
    /// </summary>
    [Theory]
    [InlineData("sticky", true)]
    [InlineData("plain", false)]
    [InlineData("link", false)]
    public async Task ASharedMountTrashIsUsedOnlyWhenSafe(string shape, bool shared)
    {
        string? other = Environment.GetEnvironmentVariable("TEKIUM_SECOND_VOLUME");
        Assert.SkipUnless(OperatingSystem.IsLinux() && !string.IsNullOrEmpty(other), "Linux with TEKIUM_SECOND_VOLUME.");
        if (!OperatingSystem.IsLinux())
        {
            return;   // unreachable after the skip; the platform analyzer (CA1416) only understands this form
        }

        CancellationToken token = TestContext.Current.CancellationToken;
        string sharedTrash = System.IO.Path.Join(other, ".Trash");
        string uid = Tekium.Commander.FileSystem.Interop.LibC.GetUserId().ToString(CultureInfo.InvariantCulture);
        string elsewhere = _folder.Combine("elsewhere");
        Directory.CreateDirectory(elsewhere);
        switch (shape)
        {
            case "sticky":
                Directory.CreateDirectory(sharedTrash);
                File.SetUnixFileMode(sharedTrash, (UnixFileMode)0b1_111_111_111);
                break;
            case "plain":
                Directory.CreateDirectory(sharedTrash);
                File.SetUnixFileMode(sharedTrash, (UnixFileMode)0b111_111_111);
                break;
            default:
                Directory.CreateSymbolicLink(sharedTrash, elsewhere);
                break;
        }

        string file = System.IO.Path.Join(other, "tekium-shared-" + Guid.NewGuid().ToString("N"));
        try
        {
            await File.WriteAllTextAsync(file, "x", token);
            var trash = new FreedesktopTrash(LocalFiles.ForCurrentOs(), _folder.Combine(".home-trash"));

            TrashedEntry entry = Assert.IsType<Trashed>((await trash.TrashAsync(VfsPath.Local(file), token)).Value).Entry;

            string expected = shared ? System.IO.Path.Join(sharedTrash, uid) : System.IO.Path.Join(other, ".Trash-" + uid);
            Assert.Equal(System.IO.Path.Join(expected, "files", System.IO.Path.GetFileName(file)), entry.Token);
            Assert.Empty(Directory.EnumerateFileSystemEntries(elsewhere));   // never through the link
            Assert.IsType<Restored>((await trash.RestoreAsync(entry, token)).Value);
        }
        finally
        {
            File.Delete(file);
            if (shape == "link")
            {
                File.Delete(sharedTrash);
            }
            else
            {
                Directory.Delete(sharedTrash, recursive: true);
            }
        }
    }

    [Fact]
    public async Task AFileBeingWrittenIsPrivateToItsOwner()
    {
        // Checks the mode reaches open(2) intact: on Apple arm64 it travels as a variadic argument (UnixFiles.CreateFile).
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions.");
        var provider = new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs());

        CreateFileResult created = await provider.CreateFileAsync(Path("a.txt"), TestContext.Current.CancellationToken);
        await using (Assert.IsType<FileCreated>(created.Value).Handle.ConfigureAwait(false))
        {
            StatResult stat = await provider.StatAsync(Path("a.txt"), TestContext.Current.CancellationToken);
            Assert.Equal(0b110_000_000, Assert.IsType<Found>(stat.Value).Entry.UnixMode);
        }
    }

    public void Dispose() => _folder.Dispose();

    private VfsPath Path(string relative) => VfsPath.Local(_folder.Combine(relative));

    private void Write(string relative, string content, DateTime lastWriteUtc)
    {
        string path = _folder.Combine(relative);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        File.SetLastWriteTimeUtc(path, lastWriteUtc);
    }

    /// <summary>Every entry under a folder, relative to the temp root with '/', sorted. Links are not followed.</summary>
    private string[] Tree(string relative)
    {
        string start = _folder.Combine(relative);
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 };
        IEnumerable<string> entries = Directory.EnumerateFileSystemEntries(start, "*", options);
        if (relative.Length > 0)
        {
            entries = entries.Prepend(start);
        }

        return [.. entries
            .Select(p => System.IO.Path.GetRelativePath(_folder.Root, p).Replace('\\', '/'))
            .Order(StringComparer.Ordinal)];
    }
}

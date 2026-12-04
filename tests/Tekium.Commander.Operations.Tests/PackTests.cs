using System.IO.Compression;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Core.Transfers;
using Tekium.Commander.FileSystem;
using Tekium.Commander.Plugin.Archives;
using Xunit;

namespace Tekium.Commander.Operations.Tests;

/// <summary>Pack, unpack and test (docs/adr/0042, 0043), on the local disk with the archives plugin's formats.</summary>
public sealed class PackTests : IAsyncDisposable
{
    private static readonly DateTime Written = new(2022, 6, 7, 8, 9, 10, DateTimeKind.Utc);

    private readonly TemporaryFolder _folder = new();
    private readonly ArchivesModule _archives = new();
    private readonly Engine _engine;

    public PackTests()
    {
        _engine = new Engine(new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs()));
        _engine.Catalog.Load(_archives);
        Directory.CreateDirectory(_folder.Combine("src/docs/empty"));
        Directory.CreateDirectory(_folder.Combine("out"));
        File.WriteAllText(_folder.Combine("src/docs/a.txt"), "alpha");
        File.WriteAllText(_folder.Combine("src/docs/ñandú.txt"), string.Concat(Enumerable.Range(0, 5000).Select(i => $"line {i}\n")));
        File.WriteAllText(_folder.Combine("src/run.sh"), "#!/bin/sh");
        File.SetLastWriteTimeUtc(_folder.Combine("src/docs/a.txt"), Written);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(_folder.Combine("src/run.sh"), (UnixFileMode)0b111_101_101);
        }
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("pack.zip")]
    [InlineData("pack.tar")]
    [InlineData("pack.tar.gz")]
    [InlineData("pack.tar.bz2")]
    public async Task WhatIsPackedUnpacksIntoAFolderNamedAfterTheArchive(string name)
    {
        VfsPath archive = Local("out/" + name);

        OperationReport packed = await _engine.RunAsync(new PackRequest([Local("src/docs"), Local("src/run.sh")], archive));

        Assert.Equal(OperationEnd.Completed, packed.End);
        Assert.Empty(packed.Failed);
        Assert.Equal(3, packed.Done);
        Assert.IsType<UndoCreatedFile>(Assert.Single(packed.Journal.Steps).Value);
        Assert.Equal([name], Directory.GetFileSystemEntries(_folder.Combine("out")).Select(Path.GetFileName));   // no temporary left

        OperationReport unpacked = await _engine.RunAsync(new UnpackRequest([archive], Local("out"), FolderPerArchive: true));

        Assert.Equal(OperationEnd.Completed, unpacked.End);
        Assert.Empty(unpacked.Failed);
        Assert.Equal("alpha", await File.ReadAllTextAsync(_folder.Combine("out/pack/docs/a.txt"), Token));
        Assert.Equal(await File.ReadAllTextAsync(_folder.Combine("src/docs/ñandú.txt"), Token), await File.ReadAllTextAsync(_folder.Combine("out/pack/docs/ñandú.txt"), Token));
        Assert.True(Directory.Exists(_folder.Combine("out/pack/docs/empty")));
        Assert.Equal(Written, File.GetLastWriteTimeUtc(_folder.Combine("out/pack/docs/a.txt")));
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal((UnixFileMode)0b111_101_101, File.GetUnixFileMode(_folder.Combine("out/pack/run.sh")));
        }
    }

    [Fact]
    public async Task UnpackingWithoutAFolderPutsTheContentStraightIntoTheTarget()
    {
        VfsPath archive = Local("pack.tgz");
        await _engine.RunAsync(new PackRequest([Local("src/docs")], Local("pack.tar.gz")));
        File.Move(_folder.Combine("pack.tar.gz"), _folder.Combine("pack.tgz"));

        OperationReport unpacked = await _engine.RunAsync(new UnpackRequest([archive], Local("out"), FolderPerArchive: false));

        Assert.Empty(unpacked.Failed);
        Assert.Equal("alpha", await File.ReadAllTextAsync(_folder.Combine("out/docs/a.txt"), Token));
    }

    [Fact]
    public async Task AFolderBeingPackedNeverTakesInTheArchiveItself()
    {
        VfsPath archive = Local("src/docs/inside.zip");

        OperationReport packed = await _engine.RunAsync(new PackRequest([Local("src/docs")], archive));

        Assert.Empty(packed.Failed);
        Assert.Empty(packed.Skipped);   // its own file is not the user's: nothing to report
        await using ZipArchive zip = await ZipFile.OpenReadAsync(_folder.Combine("src/docs/inside.zip"), Token);
        Assert.DoesNotContain(zip.Entries, e => e.Name.EndsWith(".zip", StringComparison.Ordinal) || e.Name.EndsWith(".part", StringComparison.Ordinal));
        Assert.Contains(zip.Entries, e => e.FullName == "docs/a.txt");
    }

    [Fact]
    public async Task AnArchiveReplacingOneInsideTheFolderBeingPackedLeavesTheOldOneOut()
    {
        await File.WriteAllTextAsync(_folder.Combine("src/docs/inside.zip"), "old", Token);
        _engine.Observer.Answer(ConflictAction.Overwrite);

        OperationReport packed = await _engine.RunAsync(new PackRequest([Local("src/docs")], Local("src/docs/inside.zip")));

        Assert.Empty(packed.Failed);
        Assert.Empty(packed.Skipped);
        await using ZipArchive zip = await ZipFile.OpenReadAsync(_folder.Combine("src/docs/inside.zip"), Token);
        Assert.DoesNotContain(zip.Entries, e => e.Name == "inside.zip");
    }

    [Fact]
    public async Task CancellingAZipLeavesNothingBehind()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
        _engine.Time = new SteppingTime();
        _engine.Observer.OnProgress = progress =>
        {
            if (!progress.Scanning && progress.FilesDone >= 1)
            {
                cancel.Cancel();
            }
        };

        OperationReport packed = await _engine.CancellableAsync(new PackRequest([Local("src")], Local("out/a.zip")), cancel.Token);

        Assert.Equal(OperationEnd.Cancelled, packed.End);
        Assert.Empty(Directory.GetFileSystemEntries(_folder.Combine("out")));
    }

    [Fact]
    public async Task AnExistingArchiveIsAskedAboutAndKeptWhenSkipped()
    {
        await File.WriteAllTextAsync(_folder.Combine("out/a.zip"), "old", Token);
        _engine.Observer.Answer(ConflictAction.Skip);

        OperationReport packed = await _engine.RunAsync(new PackRequest([Local("src/docs")], Local("out/a.zip")));

        Assert.Single(_engine.Observer.Asked);
        Assert.Equal("old", await File.ReadAllTextAsync(_folder.Combine("out/a.zip"), Token));
        Assert.Equal(["a.zip"], Directory.GetFiles(_folder.Combine("out")).Select(Path.GetFileName));
        Assert.Empty(packed.Journal.Steps);
    }

    [Fact]
    public async Task AnExistingArchiveReplacedIsReportedAsNotUndoable()
    {
        await File.WriteAllTextAsync(_folder.Combine("out/a.zip"), "old", Token);
        _engine.Observer.Answer(ConflictAction.Overwrite);

        OperationReport packed = await _engine.RunAsync(new PackRequest([Local("src/docs")], Local("out/a.zip")));

        Assert.Empty(packed.Failed);
        Assert.Equal(NotUndoableReason.Overwritten, Assert.Single(packed.Journal.Lost).Reason);
        await using ZipArchive zip = await ZipFile.OpenReadAsync(_folder.Combine("out/a.zip"), Token);
        Assert.Contains(zip.Entries, e => e.FullName == "docs/a.txt");
    }

    [Fact]
    public async Task CancellingMidPackLeavesNothingBehind()
    {
        for (int i = 0; i < 30; i++)
        {
            await File.WriteAllBytesAsync(_folder.Combine($"src/docs/big{i}.bin"), new byte[200_000], Token);
        }

        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
        _engine.Time = new SteppingTime();
        _engine.Observer.OnProgress = progress =>
        {
            if (progress.FilesDone >= 3)
            {
                cancel.Cancel();
            }
        };

        OperationReport packed = await _engine.CancellableAsync(new PackRequest([Local("src/docs")], Local("out/a.tar.gz")), cancel.Token);

        Assert.Equal(OperationEnd.Cancelled, packed.End);
        Assert.Empty(Directory.GetFileSystemEntries(_folder.Combine("out")));
        Assert.Empty(packed.Journal.Steps);
    }

    [Fact]
    public async Task AnArchiveOfAFormatNoPackerWritesIsRefused()
    {
        OperationReport packed = await _engine.RunAsync(new PackRequest([Local("src/docs")], Local("out/a.rar")));

        Assert.Equal(UnreadableReason.Unsupported, Assert.IsType<Unreadable>(Assert.Single(packed.Failed).Error.Value).Reason);
        Assert.Empty(Directory.GetFileSystemEntries(_folder.Combine("out")));
    }

    [Fact]
    public async Task UnpackingNeverWritesOutsideTheTarget()
    {
        string evil = _folder.Combine("evil.zip");
        await using (FileStream file = File.Create(evil))
        await using (var zip = new ZipArchive(file, ZipArchiveMode.Create))
        {
            foreach (string name in new[] { "../escaped.txt", "a/../../escaped2.txt", "/abs.txt", "ok.txt" })
            {
                await using Stream data = await zip.CreateEntry(name).OpenAsync(Token);
                await data.WriteAsync("x"u8.ToArray(), Token);
            }
        }

        await _engine.RunAsync(new UnpackRequest([Local("evil.zip")], Local("out"), FolderPerArchive: true));

        Assert.False(File.Exists(_folder.Combine("escaped.txt")));
        Assert.False(File.Exists(_folder.Combine("escaped2.txt")));
        Assert.False(File.Exists(_folder.Combine("out/escaped.txt")));
        Assert.True(File.Exists(_folder.Combine("out/evil/ok.txt")));
        Assert.All(
            Directory.GetFiles(_folder.Root, "*", SearchOption.AllDirectories),
            path => Assert.True(path.StartsWith(_folder.Combine("out"), StringComparison.Ordinal) || path.StartsWith(_folder.Combine("src"), StringComparison.Ordinal) || path == evil, path));
    }

    [Theory]
    [InlineData("t.zip")]
    [InlineData("t.tar")]
    [InlineData("t.tar.gz")]
    [InlineData("t.tar.bz2")]
    public async Task ASoundArchiveTestsClean(string name)
    {
        await _engine.RunAsync(new PackRequest([Local("src/docs"), Local("src/run.sh")], Local(name)));

        OperationReport tested = await _engine.RunAsync(new TestRequest([Local(name)]));

        Assert.Equal(OperationEnd.Completed, tested.End);
        Assert.Empty(tested.Failed);
        Assert.Equal(3, tested.Done);
        Assert.Empty(tested.Journal.Steps);
    }

    [Theory]
    [InlineData("t.zip")]
    [InlineData("t.tar.gz")]
    [InlineData("t.tar.bz2")]
    public async Task ADamagedArchiveFailsItsTest(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        await _engine.RunAsync(new PackRequest([Local("src/docs")], Local(name)));
        byte[] bytes = await File.ReadAllBytesAsync(_folder.Combine(name), Token);
        int middle = name.EndsWith(".zip", StringComparison.Ordinal) ? Array.IndexOf(bytes, (byte)'l', 200) : bytes.Length / 2;   // inside the long file's compressed data
        bytes[middle] ^= 0x55;
        await File.WriteAllBytesAsync(_folder.Combine(name), bytes, Token);

        OperationReport tested = await _engine.RunAsync(new TestRequest([Local(name)]));

        Assert.NotEmpty(tested.Failed);
        Assert.All(tested.Failed, failed => Assert.IsType<Unreadable>(failed.Error.Value));
    }

    /// <summary>Read only, through the compression library: every file comes out whole, and the test checks each CRC.</summary>
    [Theory]
    [InlineData("7Zip.solid.7z")]
    [InlineData("Rar5.solid.rar")]
    [InlineData("Rar.solid.rar")]
    public async Task A7zOrRarUnpacksAndTestsClean(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", name), _folder.Combine(name));
        string folder = Path.GetFileNameWithoutExtension(name);

        OperationReport unpacked = await _engine.RunAsync(new UnpackRequest([Local(name)], Local("out"), FolderPerArchive: true));
        OperationReport tested = await _engine.RunAsync(new TestRequest([Local(name)]));

        Assert.Equal(OperationEnd.Completed, unpacked.End);
        Assert.Empty(unpacked.Failed);
        Assert.Equal(15498, new FileInfo(_folder.Combine($"out/{folder}/тест.txt")).Length);
        Assert.Equal(45056, new FileInfo(_folder.Combine($"out/{folder}/exe/test.exe")).Length);
        Assert.Equal(40372, new FileInfo(_folder.Combine($"out/{folder}/jpg/test.jpg")).Length);
        Assert.Equal(OperationEnd.Completed, tested.End);
        Assert.Empty(tested.Failed);
        Assert.Equal(3, tested.Done);
    }

    [Fact]
    public async Task AFileThatIsNoArchiveFailsItsTest()
    {
        OperationReport tested = await _engine.RunAsync(new TestRequest([Local("src/run.sh")]));

        Assert.Equal(UnreadableReason.Unsupported, Assert.IsType<Unreadable>(Assert.Single(tested.Failed).Error.Value).Reason);
    }

    public async ValueTask DisposeAsync()
    {
        await _archives.DisposeAsync();
        _folder.Dispose();
    }

    private VfsPath Local(string relative) => VfsPath.Local(_folder.Combine(relative));
}

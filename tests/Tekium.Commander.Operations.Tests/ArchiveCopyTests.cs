using System.IO.Compression;
using Tekium.Commander.Abstractions;
using Tekium.Commander.FileSystem;
using Tekium.Commander.Plugin.Archives;
using Xunit;

namespace Tekium.Commander.Operations.Tests;

/// <summary>The engine with the zip provider as source: an archive is just another read-only file system (docs/adr/0017).</summary>
public sealed class ArchiveCopyTests : IAsyncDisposable
{
    private static readonly DateTimeOffset Archived = new(2023, 3, 4, 5, 6, 8, TimeSpan.Zero);

    private readonly TemporaryFolder _folder = new();
    private readonly ArchivesModule _archives = new();
    private readonly Engine _engine;
    private readonly string _archive;

    public ArchiveCopyTests()
    {
        _engine = new Engine(new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs()));
        _engine.Catalog.Load(_archives);
        _archive = _folder.Combine("a.zip");
        using ZipArchive zip = ZipFile.Open(_archive, ZipArchiveMode.Create);
        Add(zip, "docs/x.txt", string.Concat(Enumerable.Range(0, 3000).Select(i => $"x{i}")), CompressionLevel.Optimal);
        Add(zip, "docs/sub/y.txt", "why", CompressionLevel.NoCompression);
        zip.CreateEntry("docs/empty/");
        Directory.CreateDirectory(_folder.Combine("out"));
    }

    [Fact]
    public async Task AFolderCopiesOutOfTheArchiveWithContentAndTimes()
    {
        OperationReport report = await _engine.RunAsync(new CopyRequest([Inner("/docs")], VfsPath.Local(_folder.Combine("out"))));

        Assert.Equal(OperationEnd.Completed, report.End);
        Assert.Empty(report.Failed);
        Assert.Equal(string.Concat(Enumerable.Range(0, 3000).Select(i => $"x{i}")), await File.ReadAllTextAsync(_folder.Combine("out/docs/x.txt"), TestContext.Current.CancellationToken));
        Assert.Equal("why", await File.ReadAllTextAsync(_folder.Combine("out/docs/sub/y.txt"), TestContext.Current.CancellationToken));
        Assert.True(Directory.Exists(_folder.Combine("out/docs/empty")));
        Assert.Equal(Archived.UtcDateTime, File.GetLastWriteTimeUtc(_folder.Combine("out/docs/sub/y.txt")));
    }

    [Fact]
    public async Task NothingCopiesIntoAnArchive()
    {
        await File.WriteAllTextAsync(_folder.Combine("out/new.txt"), "n", TestContext.Current.CancellationToken);
        long before = new FileInfo(_archive).Length;

        OperationReport report = await _engine.RunAsync(new CopyRequest([VfsPath.Local(_folder.Combine("out/new.txt"))], Inner("/docs")));

        Assert.IsType<NotWritable>(Assert.Single(report.Failed).Error.Value);
        Assert.Equal(before, new FileInfo(_archive).Length);
    }

    [Fact]
    public async Task AFolderCopiesOutOfATar()
    {
        string tar = CreateTar();
        VfsPath docs = new("tar", "/docs") { Container = new VfsContainer(VfsPath.Local(tar)) };

        OperationReport report = await _engine.RunAsync(new CopyRequest([docs], VfsPath.Local(_folder.Combine("out"))));

        Assert.Equal(OperationEnd.Completed, report.End);
        Assert.Empty(report.Failed);
        Assert.Equal("ex", await File.ReadAllTextAsync(_folder.Combine("out/docs/x.txt"), TestContext.Current.CancellationToken));
        Assert.Equal("why", await File.ReadAllTextAsync(_folder.Combine("out/docs/sub/y.txt"), TestContext.Current.CancellationToken));
        Assert.Equal(Archived.UtcDateTime, File.GetLastWriteTimeUtc(_folder.Combine("out/docs/sub/y.txt")));
    }

    public async ValueTask DisposeAsync()
    {
        await _archives.DisposeAsync();
        _folder.Dispose();
    }

    /// <summary>Synchronous: setup, not the code under test.</summary>
    private string CreateTar()
    {
        string tree = _folder.Combine("tree");
        Directory.CreateDirectory(Path.Combine(tree, "docs", "sub"));
        File.WriteAllText(Path.Combine(tree, "docs", "x.txt"), "ex");
        File.WriteAllText(Path.Combine(tree, "docs", "sub", "y.txt"), "why");
        File.SetLastWriteTimeUtc(Path.Combine(tree, "docs", "sub", "y.txt"), Archived.UtcDateTime);
        string tar = _folder.Combine("b.tar");
        System.Formats.Tar.TarFile.CreateFromDirectory(tree, tar, includeBaseDirectory: false);
        return tar;
    }

    private VfsPath Inner(string path) => new("zip", path) { Container = new VfsContainer(VfsPath.Local(_archive)) };

    private static void Add(ZipArchive zip, string name, string content, CompressionLevel level)
    {
        ZipArchiveEntry entry = zip.CreateEntry(name, level);
        entry.LastWriteTime = Archived.ToLocalTime();
        using StreamWriter writer = new(entry.Open());
        writer.Write(content);
    }
}

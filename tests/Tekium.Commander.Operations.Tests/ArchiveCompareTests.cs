using System.Formats.Tar;
using System.IO.Compression;
using Tekium.Commander.Abstractions;
using Tekium.Commander.FileSystem;
using Tekium.Commander.Operations.Comparing;
using Tekium.Commander.Plugin.Archives;
using Xunit;

namespace Tekium.Commander.Operations.Tests;

/// <summary>
/// Compare by content (docs/adr/0062) through the archive providers: two entries of one archive share a provider that
/// takes one call at a time, and a deflate stream returns uneven reads; an entry against a file on disk overlaps.
/// </summary>
public sealed class ArchiveCompareTests : IAsyncDisposable
{
    private const int Length = (3 * ContentComparer.ChunkSize) + 4321;

    private readonly TemporaryFolder _folder = new();
    private readonly ArchivesModule _archives = new();
    private readonly Engine _engine;
    private readonly byte[] _content = Bytes();

    public ArchiveCompareTests()
    {
        _engine = new Engine(new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs()));
        _engine.Catalog.Load(_archives);
        string tree = _folder.Combine("tree");
        Directory.CreateDirectory(tree);
        File.WriteAllBytes(Path.Combine(tree, "same.bin"), _content);
        File.WriteAllBytes(Path.Combine(tree, "copy.bin"), _content);
        byte[] changed = [.. _content];
        changed[ContentComparer.ChunkSize + 17] ^= 0x55;
        File.WriteAllBytes(Path.Combine(tree, "changed.bin"), changed);

        ZipFile.CreateFromDirectory(tree, _folder.Combine("a.zip"), CompressionLevel.Optimal, includeBaseDirectory: false);
        using (FileStream tgz = File.Create(_folder.Combine("a.tar.gz")))
        using (var gzip = new GZipStream(tgz, CompressionLevel.Optimal))
        {
            TarFile.CreateFromDirectory(tree, gzip, includeBaseDirectory: false);
        }
    }

    [Theory]
    [InlineData("zip", "a.zip")]
    [InlineData("targz", "a.tar.gz")]
    public async Task TwoEntriesOfOneArchiveAreComparedOneReadAtATime(string scheme, string archive)
    {
        ContentComparison same = await CompareAsync(Inner(scheme, archive, "/same.bin"), Inner(scheme, archive, "/copy.bin"));
        ContentComparison changed = await CompareAsync(Inner(scheme, archive, "/same.bin"), Inner(scheme, archive, "/changed.bin"));

        Assert.Equal(new SameContent(Length), Assert.IsType<SameContent>(same.Value));
        Assert.Equal(new DifferentContent(ContentComparer.ChunkSize + 17), Assert.IsType<DifferentContent>(changed.Value));
    }

    [Fact]
    public async Task AnEntryIsComparedWithAFileOnDisk()
    {
        ContentComparison same = await CompareAsync(Inner("zip", "a.zip", "/same.bin"), VfsPath.Local(_folder.Combine("tree/copy.bin")));
        ContentComparison changed = await CompareAsync(VfsPath.Local(_folder.Combine("tree/changed.bin")), Inner("targz", "a.tar.gz", "/same.bin"));

        Assert.Equal(new SameContent(Length), Assert.IsType<SameContent>(same.Value));
        Assert.Equal(new DifferentContent(ContentComparer.ChunkSize + 17), Assert.IsType<DifferentContent>(changed.Value));
    }

    public async ValueTask DisposeAsync()
    {
        await _archives.DisposeAsync();
        _folder.Dispose();
    }

    private async Task<ContentComparison> CompareAsync(VfsPath left, VfsPath right)
    {
        OperationReport report = await _engine.RunAsync(new CompareRequest(left, right));
        Assert.Empty(report.Failed);
        Assert.Equal(OperationEnd.Completed, report.End);
        return Assert.NotNull(report.Comparison);
    }

    private VfsPath Inner(string scheme, string archive, string path) =>
        new(scheme, path) { Container = new VfsContainer(VfsPath.Local(_folder.Combine(archive))) };

    /// <summary>Compressible enough to deflate, varied enough that no shift of it matches.</summary>
    private static byte[] Bytes()
    {
        var bytes = new byte[Length];
        for (int i = 0; i < bytes.Length; i++)
        {
            bytes[i] = (byte)((i % 251) ^ (i >> 12));
        }

        return bytes;
    }
}

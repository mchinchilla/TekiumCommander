using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.FileSystem;
using Tekium.Commander.Plugin.Archives.Compressed;
using Xunit;
using static Tekium.Commander.Plugin.Archives.Tests.FixtureArchives;

namespace Tekium.Commander.Plugin.Archives.Tests;

/// <summary>tar compressed with xz, and bzip2 written by a parallel compressor (docs/adr/0043 §4).</summary>
public sealed class CompressedTarTests
{
    private readonly IFileSystemProvider _local = new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs());

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ATarXzReadsLikeATar()
    {
        await using var reader = new CompressedTarFileSystem(new ArchiveLookup(_local), CompressedTarFileSystem.XzScheme, ArchivesModule.NewXzDecoder);
        string archive = PathOf("sample.tar.xz");

        Assert.Equal(["a.txt:File:5", "dir:Directory:0"], await ListAsync(reader, archive, "/"));
        Assert.Equal("alpha"u8.ToArray(), await ReadAsync(reader, archive, "/a.txt"));
        Assert.Equal("beta"u8.ToArray(), await ReadAsync(reader, archive, "/dir/b.txt"));
    }

    [Fact]
    public async Task ADamagedTarXzIsUnreadable()
    {
        byte[] bytes = await File.ReadAllBytesAsync(PathOf("sample.tar.xz"), Token);
        bytes[bytes.Length / 2] ^= 0x10;
        string archive = Path.Combine(Path.GetTempPath(), $"tekium-{Guid.NewGuid():N}.tar.xz");
        await File.WriteAllBytesAsync(archive, bytes, Token);
        try
        {
            await using var reader = new CompressedTarFileSystem(new ArchiveLookup(_local), CompressedTarFileSystem.XzScheme, ArchivesModule.NewXzDecoder);

            ListResult listed = await reader.ListAsync(At(reader, archive, "/"), Token);

            Assert.Equal(UnreadableReason.Damaged, Assert.IsType<Unreadable>(listed.Value).Reason);
        }
        finally
        {
            File.Delete(archive);
        }
    }

    [Fact]
    public async Task ABzip2OfSeveralStreamsIsReadThroughAllOfThem()
    {
        await using var reader = new CompressedTarFileSystem(new ArchiveLookup(_local), CompressedTarFileSystem.Bzip2Scheme, ArchivesModule.NewBzip2Decoder);
        string archive = PathOf("concatenated.tar.bz2");

        Assert.Equal(["a.txt:File:5", "dir:Directory:0"], await ListAsync(reader, archive, "/"));
        Assert.Equal("beta"u8.ToArray(), await ReadAsync(reader, archive, "/dir/b.txt"));
    }
}

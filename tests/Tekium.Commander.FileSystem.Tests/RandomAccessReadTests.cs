using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Xunit;

namespace Tekium.Commander.FileSystem.Tests;

/// <summary>Local files can be read at any offset, which archive formats need (docs/adr/0016).</summary>
public sealed class RandomAccessReadTests
{
    private static readonly byte[] Content = [.. Enumerable.Range(0, 10_000).Select(i => (byte)(i * 7))];

    [Fact]
    public async Task ALocalFileReadsAtAnyOffsetWithoutMovingTheSequentialPosition()
    {
        using var temp = new TempDirectory();
        string file = Path.Combine(temp.Path, "data.bin");
        await File.WriteAllBytesAsync(file, Content, TestContext.Current.CancellationToken);
        var provider = new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs());
        CancellationToken token = TestContext.Current.CancellationToken;

        await using IReadHandle handle = Assert.IsType<Opened>((await provider.OpenReadAsync(VfsPath.Local(file), token)).Value).Handle;
        var random = Assert.IsAssignableFrom<IRandomAccessReadHandle>(handle);
        Assert.Equal(Content.Length, random.Length);

        byte[] first = new byte[100];
        Assert.Equal(100, Assert.IsType<BytesRead>((await handle.ReadAsync(first, token)).Value).Count);

        byte[] tail = new byte[64];
        Assert.Equal(64, Assert.IsType<BytesRead>((await random.ReadAtAsync(Content.Length - 64, tail, token)).Value).Count);
        Assert.Equal(Content[^64..], tail);

        byte[] next = new byte[100];
        Assert.Equal(100, Assert.IsType<BytesRead>((await handle.ReadAsync(next, token)).Value).Count);
        Assert.Equal(Content[100..200], next);

        byte[] past = new byte[16];
        Assert.Equal(0, Assert.IsType<BytesRead>((await random.ReadAtAsync(Content.Length + 5, past, token)).Value).Count);
    }

    [Fact]
    public async Task ReadsAtOffsetsFromManyThreadsAgree()
    {
        using var temp = new TempDirectory();
        string file = Path.Combine(temp.Path, "data.bin");
        await File.WriteAllBytesAsync(file, Content, TestContext.Current.CancellationToken);
        var provider = new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs());
        CancellationToken token = TestContext.Current.CancellationToken;
        await using IReadHandle handle = Assert.IsType<Opened>((await provider.OpenReadAsync(VfsPath.Local(file), token)).Value).Handle;
        var random = (IRandomAccessReadHandle)handle;

        await Parallel.ForAsync(0, 200, token, async (i, ct) =>
        {
            int offset = i * 37 % (Content.Length - 50);
            byte[] buffer = new byte[50];
            Assert.Equal(50, Assert.IsType<BytesRead>((await random.ReadAtAsync(offset, buffer, ct)).Value).Count);
            Assert.Equal(Content[offset..(offset + 50)], buffer);
        });
    }
}

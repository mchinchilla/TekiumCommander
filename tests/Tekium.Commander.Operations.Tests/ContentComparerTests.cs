using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Operations.Comparing;
using Xunit;

namespace Tekium.Commander.Operations.Tests;

/// <summary>Comparing two files byte for byte (docs/adr/0062), on one file system or two.</summary>
public sealed class ContentComparerTests
{
    private const int Chunk = ContentComparer.ChunkSize;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>Bytes that differ from one position to the next, so a shifted copy never matches.</summary>
    private static byte[] Bytes(int length)
    {
        var bytes = new byte[length];
        for (int i = 0; i < length; i++)
        {
            bytes[i] = (byte)((i * 31) + (i >> 8));
        }

        return bytes;
    }

    private static byte[] Changed(byte[] original, int at)
    {
        byte[] copy = [.. original];
        copy[at] ^= 0xFF;
        return copy;
    }

    private static ValueTask<ContentComparison> CompareAsync(MemoryFileSystem left, string leftPath, MemoryFileSystem right, string rightPath, IComparisonProgress? progress = null, CancellationToken? token = null) =>
        ContentComparer.CompareAsync(left, left.Path(leftPath), right, right.Path(rightPath), progress, token ?? Token);

    /// <summary>Two file systems whose reads stop short at different, uneven lengths, as remote and archive readers do.</summary>
    private static (MemoryFileSystem Left, MemoryFileSystem Right) Ragged()
    {
        var left = new MemoryFileSystem("left") { ReadChunk = 65_537 };
        var right = new MemoryFileSystem("right") { ReadChunk = 100_003 };
        return (left, right);
    }

    [Fact]
    public async Task TheSameBytesAreTheSameContentThoughEachSideReadsInUnevenPieces()
    {
        (MemoryFileSystem left, MemoryFileSystem right) = Ragged();
        byte[] content = Bytes((2 * Chunk) + 12_345);
        left.AddFile("/a.bin", content);
        right.AddFile("/b.bin", content);

        ContentComparison result = await CompareAsync(left, "/a.bin", right, "/b.bin");

        Assert.Equal(new SameContent(content.Length), Assert.IsType<SameContent>(result.Value));
    }

    [Fact]
    public async Task TwoEmptyFilesAreTheSame()
    {
        var fs = new MemoryFileSystem();
        fs.AddFile("/a", []);
        fs.AddFile("/b", []);

        Assert.Equal(new SameContent(0), Assert.IsType<SameContent>((await CompareAsync(fs, "/a", fs, "/b")).Value));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(Chunk - 1)]
    [InlineData(Chunk)]
    [InlineData(Chunk + 1)]
    [InlineData((2 * Chunk) + 12_344)]   // the last byte
    public async Task TheFirstDifferentByteIsWhereItIsWhicheverPieceItFallsIn(int at)
    {
        (MemoryFileSystem left, MemoryFileSystem right) = Ragged();
        byte[] content = Bytes((2 * Chunk) + 12_345);
        left.AddFile("/a.bin", content);
        right.AddFile("/b.bin", Changed(content, at));

        ContentComparison result = await CompareAsync(left, "/a.bin", right, "/b.bin");

        Assert.Equal(new DifferentContent(at), Assert.IsType<DifferentContent>(result.Value));
    }

    [Fact]
    public async Task OnlyTheFirstOfSeveralDifferencesIsReported()
    {
        var fs = new MemoryFileSystem();
        byte[] content = Bytes(5000);
        fs.AddFile("/a", content);
        fs.AddFile("/b", Changed(Changed(content, 4000), 1234));

        Assert.Equal(new DifferentContent(1234), Assert.IsType<DifferentContent>((await CompareAsync(fs, "/a", fs, "/b")).Value));
    }

    [Fact]
    public async Task FilesOfDifferentSizesAreDifferentWithoutReadingEither()
    {
        var fs = new MemoryFileSystem();
        fs.AddFile("/short", Bytes(10));
        fs.AddFile("/long", Bytes(11));   // the short one is its start: only the sizes tell them apart

        ContentComparison result = await CompareAsync(fs, "/short", fs, "/long");

        Assert.Equal(new DifferentSize(10, 11), Assert.IsType<DifferentSize>(result.Value));
        Assert.DoesNotContain(fs.Calls, call => call.StartsWith("open ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AFileThatGrowsAfterItsSizeWasReadDiffersWhereTheOtherEnds()
    {
        var fs = new MemoryFileSystem();
        fs.AddFile("/a", Bytes(100));
        fs.AddFile("/b", Bytes(100));
        fs.BeforeCall = call =>
        {
            if (call == "open /b")
            {
                fs.BeforeCall = null;
                fs.AddFile("/b", Bytes(150));   // written to while the comparison starts
            }
        };

        ContentComparison result = await CompareAsync(fs, "/a", fs, "/b");

        Assert.Equal(new DifferentContent(100), Assert.IsType<DifferentContent>(result.Value));
    }

    [Fact]
    public async Task OneFileReachedTwiceIsTheSameWithoutReadingIt()
    {
        var fs = new MemoryFileSystem();
        fs.AddFile("/a", Bytes(100));

        Assert.Equal(new SameContent(100), Assert.IsType<SameContent>((await CompareAsync(fs, "/a", fs, "/a")).Value));
        Assert.DoesNotContain(fs.Calls, call => call.StartsWith("open ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ALinkIsComparedAsTheFileItLeadsTo()
    {
        var fs = new MemoryFileSystem();
        byte[] content = Bytes(300);
        fs.AddFile("/real", content);
        fs.AddLink("/link", toDirectory: false, target: "/real");
        fs.AddFile("/copy", content);

        Assert.Equal(new SameContent(300), Assert.IsType<SameContent>((await CompareAsync(fs, "/link", fs, "/copy")).Value));
    }

    [Fact]
    public async Task ReadingFailingHalfwayIsAFailureOfThatFileNeverADifference()
    {
        (MemoryFileSystem left, MemoryFileSystem right) = Ragged();
        byte[] content = Bytes(3 * Chunk);
        left.AddFile("/a", content);
        right.AddFile("/b", content);
        right.FailOn(MemoryOp.Read, "/b", MemoryFault.Unavailable, afterBytes: Chunk + 5);

        ContentComparison result = await CompareAsync(left, "/a", right, "/b");

        ComparisonFailed failed = Assert.IsType<ComparisonFailed>(result.Value);
        Assert.Equal(right.Path("/b"), failed.Path);
        Assert.IsType<Unavailable>(failed.Error.Value);
    }

    [Fact]
    public async Task TheFirstFileFailingIsReportedAgainstTheFirstFile()
    {
        var fs = new MemoryFileSystem();
        fs.AddFile("/a", Bytes(1000));
        fs.AddFile("/b", Bytes(1000));
        fs.FailOn(MemoryOp.Read, "/a", MemoryFault.Failed);

        ComparisonFailed failed = Assert.IsType<ComparisonFailed>((await CompareAsync(fs, "/a", fs, "/b")).Value);

        Assert.Equal(fs.Path("/a"), failed.Path);
        Assert.IsType<Failed>(failed.Error.Value);
    }

    [Fact]
    public async Task AFileThatCannotBeOpenedSaysWhichAndWhy()
    {
        var fs = new MemoryFileSystem();
        fs.AddFile("/a", Bytes(10));
        fs.AddFile("/b", Bytes(10));
        fs.FailOn(MemoryOp.OpenRead, "/b", MemoryFault.Denied);

        ComparisonFailed failed = Assert.IsType<ComparisonFailed>((await CompareAsync(fs, "/a", fs, "/b")).Value);

        Assert.Equal(fs.Path("/b"), failed.Path);
        Assert.IsType<Denied>(failed.Error.Value);
    }

    [Fact]
    public async Task AFolderIsNotAFileToCompare()
    {
        var fs = new MemoryFileSystem();
        fs.AddFile("/a", Bytes(10));
        fs.AddDirectory("/folder");

        ComparisonFailed failed = Assert.IsType<ComparisonFailed>((await CompareAsync(fs, "/a", fs, "/folder")).Value);

        Assert.Equal(fs.Path("/folder"), failed.Path);
        Assert.IsType<NotAFile>(failed.Error.Value);
    }

    [Fact]
    public async Task AMissingFileIsNotFound()
    {
        var fs = new MemoryFileSystem();
        fs.AddFile("/b", Bytes(10));

        ComparisonFailed failed = Assert.IsType<ComparisonFailed>((await CompareAsync(fs, "/gone", fs, "/b")).Value);

        Assert.Equal(fs.Path("/gone"), failed.Path);
        Assert.IsType<NotFound>(failed.Error.Value);
    }

    [Fact]
    public async Task ProgressTellsTheSizeThenCountsTheBytesComparedUpToTheWholeFile()
    {
        (MemoryFileSystem left, MemoryFileSystem right) = Ragged();
        byte[] content = Bytes((2 * Chunk) + 7);
        left.AddFile("/a", content);
        right.AddFile("/b", content);
        var probe = new ComparisonProbe();

        await CompareAsync(left, "/a", right, "/b", probe);

        Assert.Equal(content.Length, probe.Size);
        Assert.Equal([Chunk, 2 * Chunk, content.Length], probe.Totals);
    }

    [Fact]
    public async Task StoppingIsAnAnswerNotAnException()
    {
        var fs = new MemoryFileSystem();
        byte[] content = Bytes(3 * Chunk);
        fs.AddFile("/a", content);
        fs.AddFile("/b", content);
        using var stop = new CancellationTokenSource();

        ContentComparison result = await CompareAsync(fs, "/a", fs, "/b", new ComparisonProbe(stop.Cancel), stop.Token);

        Assert.IsType<ComparisonCancelled>(result.Value);
    }
}

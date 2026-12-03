using System.Diagnostics.CodeAnalysis;
using System.Formats.Tar;
using System.Text;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.FileSystem;
using Tekium.Commander.Plugin.Archives.Tar;
using Xunit;

namespace Tekium.Commander.Plugin.Archives.Tests;

/// <summary>An uncompressed tar archive as a read-only folder tree (docs/adr/0019), through the real local adapter.</summary>
[Collection(ProcessAllocations.Name)]
public sealed class TarFileSystemTests : IDisposable
{
    private static readonly DateTimeOffset Written = new(2023, 4, 5, 6, 7, 8, TimeSpan.Zero);

    private readonly string _folder = Directory.CreateTempSubdirectory("tekium-tar-").FullName;
    private readonly string _archive;
    private readonly IFileSystemProvider _local = new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs());
    private readonly TarFileSystem _tar;

    public TarFileSystemTests()
    {
        _archive = Path.Combine(_folder, "a.tar");
        _tar = new TarFileSystem(new ArchiveLookup(_local));
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(TarEntryFormat.V7)]
    [InlineData(TarEntryFormat.Ustar)]
    [InlineData(TarEntryFormat.Pax)]
    [InlineData(TarEntryFormat.Gnu)]
    public async Task ReadsWhatTheReferenceWriterWritesInEachFormat(TarEntryFormat format)
    {
        string big = string.Concat(Enumerable.Range(0, 20_000).Select(i => $"line {i}\n"));
        Create(format, ("a.txt", "alpha"), ("docs/", null), ("docs/big.txt", big), ("docs/deep/c.txt", "charlie"));

        Assert.Equal(["a.txt:File:5", "docs:Directory:0"], await ListAsync("/"));
        Assert.Equal(["big.txt:File:" + big.Length, "deep:Directory:0"], await ListAsync("/docs"));
        Assert.Equal(big, await ReadAsync("/docs/big.txt"));
        Assert.Equal("charlie", await ReadAsync("/docs/deep/c.txt"));
        EntrySnapshot file = await StatAsync("/a.txt");
        Assert.Equal(Written.UtcTicks, file.LastWriteUtcTicks);
        Assert.Equal(0b110_100_000, file.UnixMode);
    }

    [Theory]
    [InlineData(TarEntryFormat.Ustar)]   // prefix + name, up to 255
    [InlineData(TarEntryFormat.Pax)]     // a "path" record
    [InlineData(TarEntryFormat.Gnu)]     // an "L" header
    public async Task LongNamesAreRead(TarEntryFormat format)
    {
        string folder = string.Concat(Enumerable.Repeat("folder/", 20)).TrimEnd('/');
        string name = format == TarEntryFormat.Ustar ? folder + "/x.txt" : folder + "/" + new string('n', 150) + ".txt";
        Create(format, (name, "long"));

        Assert.Equal("long", await ReadAsync("/" + name));
    }

    [Fact]
    public async Task AHardLinkIsASecondNameForTheEarlierFile()
    {
        new RawTar().Entry("a.txt", "alpha").Entry("b.txt", type: '1', link: "a.txt").Entry("c.txt", type: '1', link: "missing.txt").End().WriteTo(_archive);

        Assert.Equal(["a.txt:File:5", "b.txt:File:5"], await ListAsync("/"));
        Assert.Equal("alpha", await ReadAsync("/b.txt"));
    }

    [Fact]
    public async Task ALinkIsListedButNeverReadOrFollowed()
    {
        new RawTar().Entry("a.txt", "alpha").Entry("up", type: '2', link: "../../etc/passwd").End().WriteTo(_archive);

        Assert.Equal(["a.txt:File:5", "up:SymbolicLink:0"], await ListAsync("/"));
        Assert.IsType<NotAFile>((await _tar.OpenReadAsync(At("/up"), Token)).Value);
    }

    [Fact]
    public async Task TheLastOfTwoEntriesWithTheSameNameWins()
    {
        new RawTar().Entry("a.txt", "old").Entry("a.txt", "newer").End().WriteTo(_archive);

        Assert.Equal(["a.txt:File:5"], await ListAsync("/"));
        Assert.Equal("newer", await ReadAsync("/a.txt"));
    }

    [Fact]
    public async Task DevicesAndPipesAreLeftOut()
    {
        new RawTar().Entry("tty", type: '3').Entry("disk", type: '4').Entry("pipe", type: '6').Entry("a.txt", "alpha").End().WriteTo(_archive);

        Assert.Equal(["a.txt:File:5"], await ListAsync("/"));
    }

    [Fact]
    public async Task UnsafeNamesAreLeftOut()
    {
        new RawTar().Entry("../evil.txt", "x").Entry("/etc/evil", "x").Entry("a/../../evil", "x").Entry("ok.txt", "ok").End().WriteTo(_archive);

        Assert.Equal(["ok.txt:File:2"], await ListAsync("/"));
    }

    [Fact]
    public async Task SparseFilesAreListedWithTheirSizeButNotRead()
    {
        new RawTar()
            .Entry("old-sparse", Encoding.UTF8.GetBytes("data"), type: 'S', realSize: 1_000_000)
            .Pax(("GNU.sparse.name", "pax-sparse"), ("GNU.sparse.realsize", "2000000"))
            .Entry("GNUSparseFile.0/pax-sparse", "data")
            .End()
            .WriteTo(_archive);

        Assert.Equal(["old-sparse:File:1000000", "pax-sparse:File:2000000"], await ListAsync("/"));
        Assert.Equal(UnreadableReason.Unsupported, Assert.IsType<Unreadable>((await _tar.OpenReadAsync(At("/old-sparse"), Token)).Value).Reason);
        Assert.Equal(UnreadableReason.Unsupported, Assert.IsType<Unreadable>((await _tar.OpenReadAsync(At("/pax-sparse"), Token)).Value).Reason);
    }

    [Fact]
    public async Task PaxOverridesNameAndTime()
    {
        new RawTar().Pax(("path", "named by pax.txt"), ("mtime", "1700000000.25")).Entry("short", "x").End().WriteTo(_archive);

        EntrySnapshot file = await StatAsync("/named by pax.txt");
        Assert.Equal(DateTime.UnixEpoch.Ticks + (1_700_000_000 * TimeSpan.TicksPerSecond) + (TimeSpan.TicksPerSecond / 4), file.LastWriteUtcTicks);
    }

    [Fact]
    public async Task PaxValuesMayHoldBinaryBytes()
    {
        // Extended attributes (container layers, tar --xattrs) carry binary values, NULs included.
        new RawTar().Pax(("SCHILY.xattr.security.capability", "\u0001\0\0\u0002"), ("path", "after the nul.txt")).Entry("short", "x").End().WriteTo(_archive);

        Assert.Equal(["after the nul.txt:File:1"], await ListAsync("/"));
    }

    [Fact]
    public async Task IndexingSkipsOverLargeFilesInsteadOfReadingThem()
    {
        var archive = new RawTar();
        for (int i = 0; i < 200; i++)
        {
            archive.Entry($"f{i:D3}.bin", new byte[100 * 1024]);
        }

        archive.End().WriteTo(_archive);
        var counting = new CountingReads(_local);
        var tar = new TarFileSystem(new ArchiveLookup(counting));

        Assert.IsType<Listed>((await tar.ListAsync(At("/"), Token)).Value).Listing.Dispose();

        Assert.True(counting.Requested < 200 * 8 * 1024, $"indexing 200 headers asked for {counting.Requested} bytes");
    }

    [Fact]
    public async Task AnOversizedLinkNameIsNotForgottenByALaterLongName()
    {
        byte[] hostile = new byte[64 * 1024];
        hostile.AsSpan().Fill((byte)'k');
        new RawTar()
            .Entry("a.txt", "alpha")
            .Entry("././@LongLink", hostile, type: 'K')
            .Entry("././@LongLink", Encoding.UTF8.GetBytes("link.txt"), type: 'L')
            .Entry("short", type: '1', link: "a.txt")
            .End()
            .WriteTo(_archive);

        Assert.Equal(["a.txt:File:5"], await ListAsync("/"));
    }

    [Fact]
    public async Task AChecksumWrittenWithSignedBytesIsAccepted()
    {
        new RawTar().Entry("ñandú.txt", Encoding.UTF8.GetBytes("x"), signedChecksum: true).End().WriteTo(_archive);

        Assert.Equal(["ñandú.txt:File:1"], await ListAsync("/"));
    }

    [Fact]
    public async Task AnEmptyFileIsAnEmptyArchive()
    {
        await File.WriteAllBytesAsync(_archive, [], Token);

        Assert.Empty(await ListAsync("/"));
    }

    public static TheoryData<string> Damage => ["checksum", "size past the end", "huge base-256 size", "negative size", "partial header", "not a tar", "oversized pax", "malformed pax"];

    [Theory]
    [MemberData(nameof(Damage))]
    public async Task AnArchiveThatDoesNotAddUpIsDamaged(string kind)
    {
        byte[] bytes = kind switch
        {
            "checksum" => new RawTar().Entry("a.txt", Encoding.UTF8.GetBytes("a"), checksumDelta: 1).End().ToArray(),
            "size past the end" => new RawTar().Entry("a.txt", Encoding.UTF8.GetBytes("a"), sizeField: "00000077777\0"u8.ToArray()).ToArray(),
            "huge base-256 size" => new RawTar().Entry("a.txt", sizeField: RawTar.Base256(long.MaxValue - 100)).End().ToArray(),
            "negative size" => new RawTar().Entry("a.txt", sizeField: RawTar.Base256(5, negative: true)).End().ToArray(),
            "partial header" => [.. new RawTar().Entry("a.txt", "alpha").ToArray(), .. new byte[100].Select(_ => (byte)'x')],
            "not a tar" => [.. Enumerable.Range(0, 2048).Select(i => (byte)(i * 7))],
            "oversized pax" => new RawTar().Pax(("comment", new string('c', 2 * 1024 * 1024))).Entry("a.txt", "a").End().ToArray(),
            "malformed pax" => new RawTar().Entry("PaxHeader", Encoding.UTF8.GetBytes("99 path=x\n"), type: 'x').Entry("a.txt", "a").End().ToArray(),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        await File.WriteAllBytesAsync(_archive, bytes, Token);

        Assert.Equal(UnreadableReason.Damaged, Assert.IsType<Unreadable>((await _tar.ListAsync(At("/"), Token)).Value).Reason);
    }

    [Fact]
    public async Task AnOversizedLongNameLeavesOutOnlyItsEntryWithoutBeingLoaded()
    {
        byte[] hostile = new byte[32 * 1024 * 1024];
        hostile.AsSpan().Fill((byte)'a');
        new RawTar()
            .Entry("././@LongLink", hostile, type: 'L')
            .Entry("short", "x")
            .Entry("ok.txt", "ok")
            .End()
            .WriteTo(_archive);
        long before = GC.GetTotalAllocatedBytes(precise: true);

        string[] root = await ListAsync("/");

        Assert.Equal(["ok.txt:File:2"], root);
        Assert.True(GC.GetTotalAllocatedBytes(precise: true) - before < 4 * 1024 * 1024, "indexing loaded the oversized name");
    }

    [Fact]
    public async Task AnArchiveCutShortAfterIndexingIsDamagedOnRead()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows does not let a file open for reading be truncated.");
        new RawTar().Entry("a.txt", new byte[5000]).End().WriteTo(_archive);
        await ListAsync("/");
        await using IReadHandle handle = Assert.IsType<Opened>((await _tar.OpenReadAsync(At("/a.txt"), Token)).Value).Handle;

        // Truncated under the open reader: the provider rereads nothing, so the reader must notice the short read.
        await using (FileStream stream = new(_archive, FileMode.Open, FileAccess.Write))
        {
            stream.SetLength(1000);
        }

        byte[] buffer = new byte[8192];
        ReadResult read = await handle.ReadAsync(buffer, Token);
        while (read.Value is BytesRead { Count: > 0 })
        {
            read = await handle.ReadAsync(buffer, Token);
        }

        Assert.Equal(UnreadableReason.Damaged, Assert.IsType<Unreadable>(read.Value).Reason);
    }

    /// <summary>Damage anywhere must come back as results (fixed seeds): list, stat and read everything, nothing throws.</summary>
    [Fact]
    [SuppressMessage("Security", "CA5394:Do not use insecure randomness", Justification = "Fixed seeds on purpose: a failure must reproduce.")]
    public async Task RandomDamageNeverThrows()
    {
        byte[] original = new RawTar()
            .Entry("a.txt", "alpha")
            .Pax(("path", "docs/pax name.txt"), ("mtime", "1700000000.5"))
            .Entry("x", string.Concat(Enumerable.Range(0, 400).Select(i => $"b{i}")))
            .Entry("././@LongLink", Encoding.UTF8.GetBytes("docs/deep/" + new string('c', 120)), type: 'L')
            .Entry("c", "charlie")
            .Entry("docs/link", type: '1', link: "a.txt")
            .Entry("e/", type: '5')
            .End()
            .ToArray();

        for (int seed = 0; seed < 300; seed++)
        {
            var random = new Random(seed);
            byte[] damaged = (byte[])original.Clone();
            for (int flips = random.Next(1, 5); flips > 0; flips--)
            {
                damaged[random.Next(damaged.Length)] = (byte)random.Next(256);
            }

            await File.WriteAllBytesAsync(_archive, damaged, Token);
            File.SetLastWriteTimeUtc(_archive, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(seed));
            await WalkAsync(At("/"), depth: 0);
        }
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private async Task WalkAsync(VfsPath folder, int depth)
    {
        if ((await _tar.ListAsync(folder, Token)).Value is not Listed { Listing: var listing } || depth > 8)
        {
            return;
        }

        using (listing)
        {
            for (int i = 0; i < listing.Count && i < 64; i++)
            {
                VfsPath child = folder with { Path = folder.Path.TrimEnd('/') + "/" + listing.GetName(i) };
                await _tar.StatAsync(child, Token);
                if (listing[i].Kind == FileEntryKind.Directory)
                {
                    await WalkAsync(child, depth + 1);
                }
                else if (await _tar.OpenReadAsync(child, Token) is { Value: Opened { Handle: var handle } })
                {
                    await using (handle)
                    {
                        byte[] buffer = new byte[4096];
                        for (int reads = 0; reads < 1000 && (await handle.ReadAsync(buffer, Token)).Value is BytesRead { Count: > 0 }; reads++)
                        {
                        }
                    }
                }
            }
        }
    }

    private VfsPath At(string inner) => new(TarFileSystem.SchemeName, inner) { Container = new VfsContainer(VfsPath.Local(_archive)) };

    /// <summary>With TarWriter, the reference writer; a null content is a folder. Synchronous: setup, not the code under test.</summary>
    private void Create(TarEntryFormat format, params (string Name, string? Content)[] entries)
    {
        using FileStream file = File.Create(_archive);
        using var writer = new TarWriter(file, format);
        foreach ((string name, string? content) in entries)
        {
            TarEntryType type = content is null ? TarEntryType.Directory : format == TarEntryFormat.V7 ? TarEntryType.V7RegularFile : TarEntryType.RegularFile;
            TarEntry entry = format switch
            {
                TarEntryFormat.V7 => new V7TarEntry(type, name),
                TarEntryFormat.Ustar => new UstarTarEntry(type, name),
                TarEntryFormat.Pax => new PaxTarEntry(type, name),
                _ => new GnuTarEntry(type, name),
            };
            entry.ModificationTime = Written;
            entry.Mode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead;
            if (content is not null)
            {
                entry.DataStream = new MemoryStream(Encoding.UTF8.GetBytes(content));
            }

            writer.WriteEntry(entry);
        }
    }

    private async Task<string[]> ListAsync(string inner)
    {
        ListResult result = await _tar.ListAsync(At(inner), Token);
        using DirectoryListing listing = Assert.IsType<Listed>(result.Value).Listing;
        return [.. Enumerable.Range(0, listing.Count).Select(i => $"{listing.GetName(i)}:{listing[i].Kind}:{listing[i].Size}").Order(StringComparer.Ordinal)];
    }

    private async Task<EntrySnapshot> StatAsync(string inner) => Assert.IsType<Found>((await _tar.StatAsync(At(inner), Token)).Value).Entry;

    private async Task<string> ReadAsync(string inner)
    {
        await using IReadHandle handle = Assert.IsType<Opened>((await _tar.OpenReadAsync(At(inner), Token)).Value).Handle;
        using var content = new MemoryStream();
        byte[] buffer = new byte[4096];
        while (Assert.IsType<BytesRead>((await handle.ReadAsync(buffer, Token)).Value).Count is var count and > 0)
        {
            await content.WriteAsync(buffer.AsMemory(0, count), Token);
        }

        return Encoding.UTF8.GetString(content.ToArray());
    }
}

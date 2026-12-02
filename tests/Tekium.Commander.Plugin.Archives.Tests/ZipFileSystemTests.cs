using System.Diagnostics.CodeAnalysis;
using System.IO.Compression;
using System.Text;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.FileSystem;
using Tekium.Commander.Plugin.Archives.Zip;
using Xunit;

namespace Tekium.Commander.Plugin.Archives.Tests;

/// <summary>A zip archive as a read-only folder tree (docs/adr/0017), read through the real local adapter.</summary>
[Collection(ProcessAllocations.Name)]
public sealed class ZipFileSystemTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("tekium-zip-").FullName;
    private readonly string _archive;
    private readonly IFileSystemProvider _local = new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs());
    private readonly ZipFileSystem _zip;

    public ZipFileSystemTests()
    {
        _archive = Path.Combine(_folder, "a.zip");
        _zip = new ZipFileSystem(new ArchiveLookup(_local));
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ListsTheFoldersNamesImplyWithTheirFiles()
    {
        Create(("a.txt", "alpha"), ("docs/b.txt", "bravo"), ("docs/deep/c.txt", "charlie"), ("empty/", ""));

        Assert.Equal(["a.txt:File:5", "docs:Directory:0", "empty:Directory:0"], await ListAsync("/"));
        Assert.Equal(["b.txt:File:5", "deep:Directory:0"], await ListAsync("/docs"));
        Assert.Equal(["c.txt:File:7"], await ListAsync("/docs/deep/"));
        Assert.Empty(await ListAsync("/empty"));
    }

    [Theory]
    [InlineData(CompressionLevel.NoCompression)]
    [InlineData(CompressionLevel.Optimal)]
    public async Task ReadsContentExactly(CompressionLevel level)
    {
        string big = string.Concat(Enumerable.Range(0, 20_000).Select(i => $"line {i}\n"));
        Create(level, ("big.txt", big));

        Assert.Equal(big, await ReadAsync("/big.txt"));
    }

    [Fact]
    public async Task StatGivesKindSizeAndTheArchivedTime()
    {
        var written = new DateTimeOffset(2024, 5, 6, 7, 8, 10, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2024, 5, 6, 7, 8, 10, DateTimeKind.Local)));
        Create(CompressionLevel.Optimal, written, ("docs/b.txt", "bravo"));

        EntrySnapshot file = await StatAsync("/docs/b.txt");
        EntrySnapshot folder = await StatAsync("/docs");

        Assert.Equal((FileEntryKind.File, 5L), (file.Kind, file.Size));
        Assert.Equal(written.UtcTicks, file.LastWriteUtcTicks);
        Assert.Equal(FileEntryKind.Directory, folder.Kind);
        Assert.Equal(FileEntryKind.Directory, (await StatAsync("/")).Kind);
    }

    [Fact]
    public async Task MissingEntriesAndWrongKindsAreResults()
    {
        Create(("a.txt", "alpha"), ("docs/b.txt", "bravo"));

        Assert.IsType<NotFound>((await _zip.ListAsync(At("/nope"), Token)).Value);
        Assert.IsType<NotADirectory>((await _zip.ListAsync(At("/a.txt"), Token)).Value);
        Assert.IsType<NotFound>((await _zip.StatAsync(At("/docs/nope.txt"), Token)).Value);
        Assert.IsType<NotFound>((await _zip.OpenReadAsync(At("/nope.txt"), Token)).Value);
        Assert.IsType<NotAFile>((await _zip.OpenReadAsync(At("/docs"), Token)).Value);
    }

    [Fact]
    public async Task NamesKeepTheirCharacters()
    {
        Create(("año/ñandú.txt", "ñ"));

        Assert.Equal(["año:Directory:0"], await ListAsync("/"));
        Assert.Equal("ñ", await ReadAsync("/año/ñandú.txt"));
    }

    [Fact]
    public async Task NamesWithoutTheUtf8FlagAreCodePage437()
    {
        new RawZip().Add("", "x", rawName: [0x81, (byte)'x']).WriteTo(_archive);

        Assert.Equal(["üx:File:1"], await ListAsync("/"));
    }

    [Fact]
    public async Task NamesThatCouldLeaveTheTargetAreLeftOut()
    {
        Create(("../evil.txt", "1"), ("/abs.txt", "2"), ("a/../../b.txt", "3"), ("C:/win.txt", "4"), ("./dot.txt", "5"),
            ("bad\u0001name.txt", "6"), ("ok\\inner.txt", "7"));

        Assert.Equal(["ok:Directory:0"], await ListAsync("/"));
        Assert.Equal("7", await ReadAsync("/ok/inner.txt"));
    }

    [Fact]
    public async Task TheFirstOfTwoEntriesWithOneNameWins()
    {
        new RawZip().Add("same.txt", "first").Add("same.txt", "second").Add("same.txt/", "").WriteTo(_archive);

        Assert.Equal(["same.txt:File:5"], await ListAsync("/"));
        Assert.Equal("first", await ReadAsync("/same.txt"));
    }

    [Fact]
    public async Task Zip64RecordsAreRead()
    {
        new RawZip { Zip64 = true }.Add("a.txt", "alpha").Add("d/b.txt", "bravo", deflate: true).WriteTo(_archive);

        Assert.Equal(["a.txt:File:5", "d:Directory:0"], await ListAsync("/"));
        Assert.Equal("bravo", await ReadAsync("/d/b.txt"));
    }

    [Fact]
    public async Task DataBeforeTheArchiveShiftsEveryOffset()
    {
        new RawZip { Prefix = 1000 }.Add("a.txt", "alpha").Add("b.txt", "bravo", deflate: true).WriteTo(_archive);

        Assert.Equal("alpha", await ReadAsync("/a.txt"));
        Assert.Equal("bravo", await ReadAsync("/b.txt"));
    }

    [Theory]
    [InlineData("random")]
    [InlineData("truncated")]
    [InlineData("empty")]
    public async Task AnArchiveThatIsNotOneIsDamaged(string kind)
    {
        Create(("a.txt", "alpha"), ("b.txt", "bravo"));
        Rewrite(bytes => kind switch
        {
            "random" => [.. Enumerable.Range(0, 4096).Select(i => (byte)(i * 31 + 7))],
            "truncated" => bytes[..^30],
            _ => [],
        });

        Assert.Equal(new Unreadable(At("/"), UnreadableReason.Damaged) with { Path = VfsPath.Inside(VfsPath.Local(_archive), "zip") },
            (await _zip.ListAsync(At("/"), Token)).Value);
    }

    [Fact]
    public async Task ContentThatDoesNotMatchItsChecksumIsDamaged()
    {
        new RawZip().Add("a.txt", "alpha", crc: 12345).WriteTo(_archive);

        Assert.Equal(UnreadableReason.Damaged, await ReadFailureAsync("/a.txt"));
    }

    [Fact]
    public async Task CorruptCompressedDataIsDamaged()
    {
        string text = string.Concat(Enumerable.Range(0, 5000).Select(i => $"{i * 7919 % 1000:D3}"));
        new RawZip().Add("a.txt", text, deflate: true).WriteTo(_archive);
        Rewrite(bytes =>
        {
            for (int i = 60; i < 200; i++)
            {
                bytes[i] ^= 0x5A;
            }

            return bytes;
        });

        Assert.Equal(UnreadableReason.Damaged, await ReadFailureAsync("/a.txt"));
    }

    [Fact]
    public async Task AnEntryThatInflatesPastItsDeclaredSizeStopsThere()
    {
        new RawZip().Add("bomb.txt", new string('x', 100_000), deflate: true, declaredSize: 10).WriteTo(_archive);

        Assert.Equal(UnreadableReason.Damaged, await ReadFailureAsync("/bomb.txt", maxDelivered: 10));
    }

    [Fact]
    public async Task EncryptedEntriesAreListedButNotRead()
    {
        new RawZip().Add("secret.txt", "s", flags: 1).WriteTo(_archive);

        Assert.Equal(["secret.txt:File:1"], await ListAsync("/"));
        Assert.Equal(new Unreadable(At("/secret.txt"), UnreadableReason.Encrypted), (await _zip.OpenReadAsync(At("/secret.txt"), Token)).Value);
    }

    [Fact]
    public async Task AnUnknownMethodIsUnsupported()
    {
        new RawZip().Add("lzma.txt", "x", method: 14).WriteTo(_archive);

        Assert.Equal(new Unreadable(At("/lzma.txt"), UnreadableReason.Unsupported), (await _zip.OpenReadAsync(At("/lzma.txt"), Token)).Value);
    }

    [Fact]
    public async Task AChangedArchiveIsReadAgain()
    {
        Create(("a.txt", "alpha"));
        Assert.Equal(["a.txt:File:5"], await ListAsync("/"));

        File.Delete(_archive);
        Create(("b.txt", "bravo!"));
        File.SetLastWriteTimeUtc(_archive, DateTime.UtcNow.AddMinutes(1));

        Assert.Equal(["b.txt:File:6"], await ListAsync("/"));
    }

    [Fact]
    public async Task AnArchiveThatIsGoneIsNotFound()
    {
        Create(("a.txt", "alpha"));
        await ListAsync("/");
        File.Delete(_archive);

        Assert.IsType<NotFound>((await _zip.ListAsync(At("/"), Token)).Value);
    }

    [Fact]
    public async Task AnArchiveThatCanOnlyBeReadFrontToBackIsUnsupported()
    {
        Create(("a.txt", "alpha"));
        var zip = new ZipFileSystem(new ArchiveLookup(new SequentialOnly(_local)));

        ListResult result = await zip.ListAsync(At("/"), Token);

        Assert.Equal(new Unreadable(At("/"), UnreadableReason.Unsupported), result.Value);
    }

    [Fact]
    public async Task AnArchiveWhoseFileSystemIsGoneIsNotFound()
    {
        Create(("a.txt", "alpha"));

        Assert.IsType<NotFound>((await new ZipFileSystem(new ArchiveLookup()).ListAsync(At("/"), Token)).Value);
    }

    [Fact]
    public async Task ManyEntriesListWithoutAllocatingPerEntry()
    {
        Create(CompressionLevel.NoCompression, [.. Enumerable.Range(0, 20_000).Select(i => ($"f/{i:D5}.txt", ""))]);

        await ListAsync("/f");   // index built
        long before = GC.GetAllocatedBytesForCurrentThread();
        ListResult result = await _zip.ListAsync(At("/f"), Token);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        using DirectoryListing listing = Assert.IsType<Listed>(result.Value).Listing;
        Assert.Equal(20_000, listing.Count);
        Assert.True(allocated < 20_000 * 8, $"listing allocated {allocated} bytes");
    }

    [Fact]
    public async Task AnOffsetThatWouldOverflowIsDamagedNotAnException()
    {
        // The end record understates the directory's offset, so every entry offset shifts by one: from the largest
        // 64-bit offset, that wraps negative unless checked.
        new RawZip { Zip64 = true, DirectoryOffsetUnderstatedBy = 1 }.Add("a.txt", "alpha", centralOffset: long.MaxValue).WriteTo(_archive);

        Assert.Equal(UnreadableReason.Damaged, Assert.IsType<Unreadable>((await _zip.ListAsync(At("/"), Token)).Value).Reason);
    }

    [Fact]
    public async Task ACompressedSizeBeyondTheArchiveIsDamaged()
    {
        new RawZip { Zip64 = true }.Add("a.txt", "alpha", centralCompressedSize: long.MaxValue - 10).WriteTo(_archive);

        Assert.Equal(UnreadableReason.Damaged, Assert.IsType<Unreadable>((await _zip.ListAsync(At("/"), Token)).Value).Reason);
    }

    [Fact]
    public async Task AHugeDeepNameIsLeftOutWithoutHoldingItsPaths()
    {
        string deep = string.Concat(Enumerable.Repeat("a/", 32_000)) + "x.txt";
        new RawZip().Add(deep, "x").Add("ok.txt", "ok").WriteTo(_archive);
        long before = GC.GetTotalAllocatedBytes(precise: true);

        string[] root = await ListAsync("/");

        Assert.Equal(["ok.txt:File:2"], root);
        Assert.True(GC.GetTotalAllocatedBytes(precise: true) - before < 50_000_000, "indexing one deep name allocated too much");
    }

    [Fact]
    public async Task AnEntryWithoutAValidTimeTakesTheArchives()
    {
        new RawZip().Add("a.txt", "alpha", dosDate: 0).WriteTo(_archive);
        long archiveTicks = File.GetLastWriteTimeUtc(_archive).Ticks;

        Assert.Equal(archiveTicks, (await StatAsync("/a.txt")).LastWriteUtcTicks);
    }

    /// <summary>
    /// Damage anywhere must come back as results: list every folder, stat and read every entry of archives with bytes
    /// overwritten at random (fixed seeds), and nothing may throw.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [SuppressMessage("Security", "CA5394:Do not use insecure randomness", Justification = "Fixed seeds on purpose: a failure must reproduce.")]
    public async Task RandomDamageNeverThrows(bool zip64)
    {
        string pristine = Path.Combine(_folder, "pristine.zip");
        new RawZip { Zip64 = zip64 }
            .Add("a.txt", "alpha")
            .Add("docs/b.txt", string.Concat(Enumerable.Range(0, 400).Select(i => $"b{i}")), deflate: true)
            .Add("docs/deep/c.txt", "charlie", deflate: true)
            .Add("e/", "")
            .WriteTo(pristine);
        byte[] original = await File.ReadAllBytesAsync(pristine, Token);

        for (int seed = 0; seed < 300; seed++)
        {
            var random = new Random(seed);
            byte[] damaged = (byte[])original.Clone();
            for (int flips = random.Next(1, 5); flips > 0; flips--)
            {
                damaged[random.Next(damaged.Length)] = (byte)random.Next(256);
            }

            Overwrite(damaged, seed);
            await WalkAsync(At("/"), depth: 0);
        }
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>A different time per round, so the index is never reused across rounds.</summary>
    private void Overwrite(byte[] bytes, int round)
    {
        File.WriteAllBytes(_archive, bytes);
        File.SetLastWriteTimeUtc(_archive, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(round));
    }

    private async Task WalkAsync(VfsPath folder, int depth)
    {
        ListResult listed = await _zip.ListAsync(folder, Token);
        if (listed.Value is not Listed { Listing: var listing } || depth > 8)
        {
            return;
        }

        using (listing)
        {
            for (int i = 0; i < listing.Count && i < 64; i++)
            {
                VfsPath child = folder with { Path = folder.Path.TrimEnd('/') + "/" + listing.GetName(i) };
                await _zip.StatAsync(child, Token);
                if (listing[i].Kind == FileEntryKind.Directory)
                {
                    await WalkAsync(child, depth + 1);
                }
                else if (await _zip.OpenReadAsync(child, Token) is { Value: Opened { Handle: var handle } })
                {
                    await using (handle)
                    {
                        byte[] buffer = new byte[4096];
                        for (int reads = 0; reads < 1000; reads++)
                        {
                            if ((await handle.ReadAsync(buffer, Token)).Value is not BytesRead { Count: > 0 })
                            {
                                break;
                            }
                        }
                    }
                }
            }
        }
    }

    private VfsPath At(string inner) => new(ZipFileSystem.SchemeName, inner) { Container = new VfsContainer(VfsPath.Local(_archive)) };

    private void Create(params (string Name, string Content)[] entries) => Create(CompressionLevel.Optimal, entries);

    private void Create(CompressionLevel level, params (string Name, string Content)[] entries) => Create(level, null, entries);

    /// <summary>With ZipArchive, the reference writer. Synchronous on purpose: setup, not the code under test.</summary>
    private void Create(CompressionLevel level, DateTimeOffset? time, params (string Name, string Content)[] entries)
    {
        using ZipArchive zip = ZipFile.Open(_archive, ZipArchiveMode.Create);
        foreach ((string name, string content) in entries)
        {
            ZipArchiveEntry entry = zip.CreateEntry(name, level);
            if (time is { } when)
            {
                entry.LastWriteTime = when;
            }

            if (name.Length > 0 && name[^1] != '/' && content.Length > 0)
            {
                using StreamWriter writer = new(entry.Open());
                writer.Write(content);
            }
        }
    }

    private void Rewrite(Func<byte[], byte[]> change) => File.WriteAllBytes(_archive, change(File.ReadAllBytes(_archive)));

    private async Task<string[]> ListAsync(string inner)
    {
        ListResult result = await _zip.ListAsync(At(inner), Token);
        using DirectoryListing listing = Assert.IsType<Listed>(result.Value).Listing;
        return [.. Enumerable.Range(0, listing.Count).Select(i => $"{listing.GetName(i)}:{listing[i].Kind}:{listing[i].Size}").Order(StringComparer.Ordinal)];
    }

    private async Task<EntrySnapshot> StatAsync(string inner) => Assert.IsType<Found>((await _zip.StatAsync(At(inner), Token)).Value).Entry;

    private async Task<string> ReadAsync(string inner)
    {
        await using IReadHandle handle = Assert.IsType<Opened>((await _zip.OpenReadAsync(At(inner), Token)).Value).Handle;
        using var content = new MemoryStream();
        byte[] buffer = new byte[4096];
        while (true)
        {
            int count = Assert.IsType<BytesRead>((await handle.ReadAsync(buffer, Token)).Value).Count;
            if (count == 0)
            {
                return Encoding.UTF8.GetString(content.ToArray());
            }

            await content.WriteAsync(buffer.AsMemory(0, count), Token);
        }
    }

    /// <summary>Reads to the end and returns why it stopped early; fails if it read cleanly.</summary>
    /// <param name="inner">The entry.</param>
    /// <param name="maxDelivered">The most content it may hand out before stopping.</param>
    private async Task<UnreadableReason> ReadFailureAsync(string inner, long maxDelivered = long.MaxValue)
    {
        await using IReadHandle handle = Assert.IsType<Opened>((await _zip.OpenReadAsync(At(inner), Token)).Value).Handle;
        byte[] buffer = new byte[4096];
        long delivered = 0;
        for (int guard = 0; guard < 10_000; guard++)
        {
            ReadResult read = await handle.ReadAsync(buffer, Token);
            if (read.Value is Unreadable unreadable)
            {
                Assert.Equal(At(inner), unreadable.Path);
                return unreadable.Reason;
            }

            int count = Assert.IsType<BytesRead>(read.Value).Count;
            Assert.NotEqual(0, count);
            delivered += count;
            Assert.True(delivered <= maxDelivered, $"handed out {delivered} bytes, more than {maxDelivered}");
        }

        throw new InvalidOperationException("The read never ended.");
    }
}

using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Packing;
using Tekium.Commander.FileSystem;
using Tekium.Commander.Plugin.Archives.Compressed;
using Tekium.Commander.Plugin.Archives.Packing;
using Tekium.Commander.Plugin.Archives.Tar;
using Tekium.Commander.Plugin.Archives.Zip;
using Xunit;

namespace Tekium.Commander.Plugin.Archives.Tests;

/// <summary>
/// Packing into zip, tar, tar.gz and tar.bz2 (docs/adr/0042, 0043): what is written reads back, with this plugin's readers and with
/// the reference ones; and a step that fails leaves the archive abandoned, never half-right.
/// </summary>
[Collection(ProcessAllocations.Name)]
public sealed class PackerTests : IDisposable
{
    private const int Executable = 0b111_101_101;   // 0755
    private static readonly DateTime Written = new(2021, 2, 3, 4, 5, 6, DateTimeKind.Utc);

    /// <summary>Over 100 bytes and not ASCII: ustar cannot hold it, PAX can.</summary>
    private static readonly string LongName = "carpeta/" + new string('ñ', 70) + "-" + new string('n', 60) + ".txt";

    private readonly string _folder = Directory.CreateTempSubdirectory("tekium-pack-").FullName;
    private readonly IFileSystemProvider _local = new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs());

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static TheoryData<string> Formats => [".zip", ".tar", ".tar.gz", ".tar.bz2"];

    [Theory]
    [MemberData(nameof(Formats))]
    public async Task WhatIsPackedReadsBackThroughThisPluginsReaders(string suffix)
    {
        byte[] big = Random(300_000);
        string archive = await PackAsync(suffix, Sample(big));
        IFileSystemProvider reader = Reader(suffix);

        Assert.Equal(["a.txt:File:5", "carpeta:Directory:0", "empty:Directory:0", "run.sh:File:9"], await ListAsync(reader, archive, "/"));
        Assert.Equal([LongName["carpeta/".Length..] + ":File:" + big.Length], await ListAsync(reader, archive, "/carpeta"));
        Assert.Empty(await ListAsync(reader, archive, "/empty"));
        Assert.Equal(big, await ReadAsync(reader, archive, "/" + LongName));
        Assert.Equal("alpha"u8.ToArray(), await ReadAsync(reader, archive, "/a.txt"));

        EntrySnapshot run = await StatAsync(reader, archive, "/run.sh");
        Assert.Equal(Written.Ticks, run.LastWriteUtcTicks);
        if (suffix != ".zip" || !OperatingSystem.IsWindows())   // .NET marks a zip made on Windows as from FAT: no mode
        {
            Assert.Equal(Executable, run.UnixMode);
        }
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public async Task WhatIsPackedReadsBackThroughTheReferenceReaders(string suffix)
    {
        byte[] big = Random(100_000);
        string archive = await PackAsync(suffix, Sample(big));
        var read = new Dictionary<string, byte[]>(StringComparer.Ordinal);

        if (suffix == ".zip")
        {
            await using ZipArchive zip = await ZipFile.OpenReadAsync(archive, Token);
            foreach (ZipArchiveEntry entry in zip.Entries)
            {
                using var copy = new MemoryStream();
                await using (Stream data = await entry.OpenAsync(Token))
                {
                    await data.CopyToAsync(copy, Token);
                }

                read[entry.FullName] = copy.ToArray();
            }
        }
        else
        {
            await using FileStream file = File.OpenRead(archive);
            await using Stream tar = suffix switch
            {
                ".tar" => file,
                ".tar.gz" => new GZipStream(file, CompressionMode.Decompress),
                _ => new SharpCompress.Compressors.BZip2.BZip2Stream(file, SharpCompress.Compressors.CompressionMode.Decompress, decompressConcatenated: true),
            };
            await using var reader = new TarReader(tar);
            while (await reader.GetNextEntryAsync(copyData: true, Token) is { } entry)
            {
                using var copy = new MemoryStream();
                if (entry.DataStream is { } data)
                {
                    await data.CopyToAsync(copy, Token);
                }

                read[entry.Name] = copy.ToArray();
                if (entry.Name == "run.sh")
                {
                    Assert.Equal(Executable, (int)entry.Mode);
                    Assert.Equal(Written, entry.ModificationTime.UtcDateTime);
                }
            }
        }

        Assert.Equal(["a.txt", "carpeta/", LongName, "empty/", "run.sh"], read.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(big, read[LongName]);
    }

    [Theory]
    [InlineData(".zip", 4)]
    [InlineData(".zip", 6)]
    [InlineData(".tar", 4)]
    [InlineData(".tar", 6)]
    [InlineData(".tar.gz", 4)]
    [InlineData(".tar.gz", 6)]
    [InlineData(".tar.bz2", 4)]
    [InlineData(".tar.bz2", 6)]
    public async Task AFileThatIsNotTheSizeItWasAddedWithFailsItsStep(string suffix, int actual)
    {
        IArchivePacker packer = Packer(suffix);
        await using var output = new MemoryOutput();
        await using IArchiveWriter writer = packer.Create(output);

        await using var content = new BytesContent(new byte[actual]);
        PackResult result = await writer.AddFileAsync(new PackEntry("x.txt", 5, 0, null), content, Token);

        ContentChanged changed = Assert.IsType<ContentChanged>(result.Value);
        Assert.Equal(5, changed.Expected);
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public async Task AWriteThatFailsIsReportedAndNothingMoreIsWritten(string suffix)
    {
        await using var output = new MemoryOutput { FailAfter = 1000 };
        PackResult failed;
        await using (IArchiveWriter writer = Packer(suffix).Create(output))
        {
            // Past one bzip2 block (900 KB of input): bzip2 writes nothing before a block is full.
            await using var content = new BytesContent(Random(2_000_000));
            failed = await writer.AddFileAsync(new PackEntry("x.bin", 2_000_000, 0, null), content, Token);
        }

        Assert.IsType<NoSpace>(Assert.IsType<OutputNotWritten>(failed.Value).Result.Value);
        Assert.Equal(0, output.WritesAfterFailure);
    }

    [Theory]
    [InlineData(".tar.gz", 20)]      // in the gzip header's fixed fields: no longer gzip
    [InlineData(".tar.gz", -6)]      // in the trailer's CRC: every byte inflates, the check fails
    [InlineData(".tar.gz", 400)]     // inside the deflate data
    [InlineData(".tar.bz2", 2)]      // the bzip2 magic's block size
    [InlineData(".tar.bz2", 400)]    // inside the first block
    [InlineData(".tar.bz2", -3)]     // in the stream's combined CRC
    public async Task OneDamagedByteMakesACompressedTarUnreadable(string suffix, int at)
    {
        string archive = await PackAsync(suffix, Sample(Random(50_000)));
        byte[] bytes = await File.ReadAllBytesAsync(archive, Token);
        int offset = at >= 0 ? at : bytes.Length + at;
        bytes[offset] ^= 0x55;
        await File.WriteAllBytesAsync(archive, bytes, Token);

        ListResult listed = await Reader(suffix).ListAsync(At(suffix, archive, "/"), Token);

        Assert.Equal(UnreadableReason.Damaged, Assert.IsType<Unreadable>(listed.Value).Reason);
    }

    [Theory]
    [InlineData(".tar.gz")]
    [InlineData(".tar.bz2")]
    public async Task ATruncatedCompressedTarIsUnreadable(string suffix)
    {
        string archive = await PackAsync(suffix, Sample(Random(50_000)));
        byte[] bytes = await File.ReadAllBytesAsync(archive, Token);
        await File.WriteAllBytesAsync(archive, bytes[..(bytes.Length - 30)], Token);

        ListResult listed = await Reader(suffix).ListAsync(At(suffix, archive, "/"), Token);

        Assert.Equal(UnreadableReason.Damaged, Assert.IsType<Unreadable>(listed.Value).Reason);
    }

    [Theory]
    [InlineData(".tar.gz")]
    [InlineData(".tar.bz2")]
    public async Task ReadingEveryEntryInArchiveOrderDecodesTheArchiveOnceAfterIndexingIt(string suffix)
    {
        var entries = new List<(PackEntry, byte[]?)>();
        for (int i = 0; i < 40; i++)
        {
            byte[] content = Random(20_000 + i);
            entries.Add((new PackEntry($"f{i:00}.bin", content.Length, Written.Ticks, null), content));
        }

        string archive = await PackAsync(suffix, entries);
        var reader = (CompressedTarFileSystem)Reader(suffix);
        await using (reader)
        {
            await ListAsync(reader, archive, "/");
            long indexed = reader.Decoded;

            foreach ((PackEntry entry, byte[]? content) in entries)
            {
                Assert.Equal(content, await ReadAsync(reader, archive, "/" + entry.Name));
            }

            long tarLength = entries.Sum(e => 512 + ((e.Item1.Size + 511) / 512 * 512)) + 1024;
            Assert.InRange(indexed, tarLength, tarLength + 10_240);   // tar's own padding at most
            Assert.InRange(reader.Decoded - indexed, 0, tarLength);
        }
    }

    [Theory]
    [InlineData(".tar.gz")]
    [InlineData(".tar.bz2")]
    public async Task ReadingBackwardDecodesAgainFromTheStartAndStillReadsRight(string suffix)
    {
        byte[] first = Random(150_000);
        byte[] second = Random(150_000);
        string archive = await PackAsync(suffix, [(new PackEntry("1.bin", first.Length, 0, null), first), (new PackEntry("2.bin", second.Length, 0, null), second)]);
        var reader = (CompressedTarFileSystem)Reader(suffix);
        await using (reader)
        {
            Assert.Equal(second, await ReadAsync(reader, archive, "/2.bin"));
            Assert.Equal(first, await ReadAsync(reader, archive, "/1.bin"));
            Assert.Equal(second, await ReadAsync(reader, archive, "/2.bin"));
        }
    }

    [Theory]
    [InlineData(1980, 1, 1)]     // the first zip date in UTC: before it in any zone west of Greenwich
    [InlineData(1970, 1, 1)]
    [InlineData(2107, 12, 31)]   // the last: after it in any zone east
    public async Task AZipEntryDatedAtTheEdgeOfWhatZipKeepsIsPackedWithoutItsDate(int year, int month, int day)
    {
        long ticks = new DateTime(year, month, day, 0, 0, 0, DateTimeKind.Utc).Ticks;

        string archive = await PackAsync(".zip", [(new PackEntry("x.txt", 1, ticks, null), "x"u8.ToArray())]);

        await using ZipArchive zip = await ZipFile.OpenReadAsync(archive, Token);
        Assert.Equal("x.txt", Assert.Single(zip.Entries).FullName);
    }

    [Fact]
    public async Task AFileOf8GiBOrMoreHasItsSizeInAPaxRecord()
    {
        const long Size = 9L << 30;
        byte[] header = TarHeaderWriter.Build("huge.bin", (byte)'0', Size, 0x1A4, 1_000_000_000);

        // Forward only, as a tar arrives through a pipe: the reader does not try to skip 9 GiB that are not there.
        var pipe = new System.IO.Pipelines.Pipe();
        await pipe.Writer.WriteAsync(header, Token);
        await pipe.Writer.CompleteAsync();
        await using var reader = new TarReader(pipe.Reader.AsStream());
        TarEntry? entry = await reader.GetNextEntryAsync(copyData: false, Token);

        Assert.NotNull(entry);
        Assert.Equal(("huge.bin", Size), (entry.Name, entry.Length));
    }

    [Fact]
    public async Task ACompressedTarWithAHostileSizeIsDamagedNotAnException()
    {
        byte[] header = TarHeaderWriter.Build("x.bin", (byte)'0', 0, 0x1A4, 0);
        header[124] = 0x80;   // base-256 size, near long.MaxValue: its end would overflow
        header.AsSpan(125, 11).Fill(0xFF);
        header[125] = 0x7F;
        header.AsSpan(128, 8).Fill(0xFF);
        header.AsSpan(148, 8).Fill((byte)' ');
        int sum = 0;
        foreach (byte b in header)
        {
            sum += b;
        }

        Encoding.ASCII.GetBytes(Convert.ToString(sum, 8).PadLeft(6, '0') + "\0 ").CopyTo(header, 148);
        string archive = Path.Combine(_folder, "hostile.tar.gz");
        await using (FileStream file = File.Create(archive))
        await using (var gzip = new GZipStream(file, CompressionLevel.Fastest))
        {
            await gzip.WriteAsync(header, Token);
            await gzip.WriteAsync(new byte[4096], Token);
        }

        ListResult listed = await Reader(".tar.gz").ListAsync(At(".tar.gz", archive, "/"), Token);

        Assert.Equal(UnreadableReason.Damaged, Assert.IsType<Unreadable>(listed.Value).Reason);
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public async Task TheSystemsOwnToolsReadWhatIsPacked(string suffix)
    {
        ArgumentNullException.ThrowIfNull(suffix);
        string archive = await PackAsync(suffix, Sample(Random(100_000)));
        string into = Directory.CreateDirectory(Path.Combine(_folder, "extracted")).FullName;

        if (suffix == ".zip")
        {
            Assert.SkipUnless(await RunsAsync("unzip", "-v"), "unzip is not installed");
            Assert.Equal(0, await RunAsync("unzip", "-tq", archive));
            if (OperatingSystem.IsWindows())
            {
                // The unzip on Windows runners comes with Git and ignores the UTF-8 flag, so it mangles the names; the
                // system's own tar (bsdtar) honours it, as Explorer does.
                Assert.Equal(0, await RunAsync(Path.Combine(Environment.SystemDirectory, "tar.exe"), "-xf", archive, "-C", into));
            }
            else
            {
                Assert.Equal(0, await RunAsync("unzip", "-q", archive, "-d", into));
            }
        }
        else
        {
            if (suffix == ".tar.gz")
            {
                Assert.SkipUnless(await RunsAsync("gzip", "--version"), "gzip is not installed");
                Assert.Equal(0, await RunAsync("gzip", "-t", archive));
            }

            if (suffix == ".tar.bz2")
            {
                Assert.SkipUnless(await RunsAsync("bzip2", "--help"), "bzip2 is not installed");
                Assert.Equal(0, await RunAsync("bzip2", "-t", archive));

                // Decompressed by bzip2 itself: not every tar (Windows' own) has bzip2 built in.
                Assert.Equal(0, await RunAsync("bzip2", "-dk", archive));
                archive = archive[..^".bz2".Length];
            }

            Assert.Equal(0, await RunAsync("tar", "-xf", archive, "-C", into));
        }

        Assert.Equal("alpha", await File.ReadAllTextAsync(Path.Combine(into, "a.txt"), Token));
        Assert.Equal(100_000, new FileInfo(Path.Combine(into, LongName)).Length);
        Assert.True(Directory.Exists(Path.Combine(into, "empty")));
        Assert.Equal(Written, File.GetLastWriteTimeUtc(Path.Combine(into, "run.sh")));
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal((UnixFileMode)Executable, File.GetUnixFileMode(Path.Combine(into, "run.sh")) & (UnixFileMode)0x1FF);
        }
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static async Task<bool> RunsAsync(string tool, string argument)
    {
        try
        {
            return await RunAsync(tool, argument) == 0;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;   // not installed
        }
    }

    private static async Task<int> RunAsync(string tool, params string[] arguments)
    {
        var start = new System.Diagnostics.ProcessStartInfo(tool) { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = System.Diagnostics.Process.Start(start)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync(Token);
        Task<string> error = process.StandardError.ReadToEndAsync(Token);
        await process.WaitForExitAsync(Token);
        TestContext.Current.SendDiagnosticMessage($"{tool}: {await output}{await error}");
        return process.ExitCode;
    }

    private static List<(PackEntry Entry, byte[]? Content)> Sample(byte[] big) =>
    [
        (new PackEntry("a.txt", 5, Written.Ticks, 0b110_100_100), "alpha"u8.ToArray()),
        (new PackEntry("carpeta", 0, Written.Ticks, null), null),
        (new PackEntry(LongName, big.Length, Written.Ticks, null), big),
        (new PackEntry("empty", 0, Written.Ticks, null), null),
        (new PackEntry("run.sh", 9, Written.Ticks, Executable), "#!/bin/sh"u8.ToArray()),
    ];

    private static IArchivePacker Packer(string suffix) => suffix switch
    {
        ".zip" => new ZipPacker(),
        ".tar" => new TarPacker(".tar", "TAR", null),
        ".tar.gz" => new TarPacker(".tar.gz", "TAR.GZ", output => new GZipStream(output, CompressionLevel.Optimal, leaveOpen: true)),
        _ => new TarPacker(".tar.bz2", "TAR.BZ2", output => new Bzip2Output(output)),
    };

    private static byte[] Random(int length)
    {
        byte[] bytes = new byte[length];
        uint state = (uint)length | 1;
        for (int i = 0; i < length / 2; i++)   // half noise, half zeros: compressible, not trivially
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            bytes[i] = (byte)state;
        }

        return bytes;
    }

    private static string Scheme(string suffix) => suffix switch
    {
        ".zip" => ZipFileSystem.SchemeName,
        ".tar" => TarFileSystem.SchemeName,
        ".tar.gz" => CompressedTarFileSystem.GzipScheme,
        _ => CompressedTarFileSystem.Bzip2Scheme,
    };

    private static string SuffixOf(IFileSystemProvider reader) => reader.Scheme switch
    {
        ZipFileSystem.SchemeName => ".zip",
        TarFileSystem.SchemeName => ".tar",
        CompressedTarFileSystem.GzipScheme => ".tar.gz",
        _ => ".tar.bz2",
    };

    private static VfsPath At(string suffix, string archive, string inner) =>
        new(Scheme(suffix), inner) { Container = new VfsContainer(VfsPath.Local(archive)) };

    private static async Task<string[]> ListAsync(IFileSystemProvider reader, string archive, string inner)
    {
        string suffix = SuffixOf(reader);
        ListResult result = await reader.ListAsync(At(suffix, archive, inner), Token);
        using DirectoryListing listing = Assert.IsType<Listed>(result.Value).Listing;
        return [.. Enumerable.Range(0, listing.Count).Select(i => $"{listing.GetName(i)}:{listing[i].Kind}:{listing[i].Size}").Order(StringComparer.Ordinal)];
    }

    private static async Task<EntrySnapshot> StatAsync(IFileSystemProvider reader, string archive, string inner)
    {
        string suffix = SuffixOf(reader);
        return Assert.IsType<Found>((await reader.StatAsync(At(suffix, archive, inner), Token)).Value).Entry;
    }

    private static async Task<byte[]> ReadAsync(IFileSystemProvider reader, string archive, string inner)
    {
        string suffix = SuffixOf(reader);
        await using IReadHandle handle = Assert.IsType<Opened>((await reader.OpenReadAsync(At(suffix, archive, inner), Token)).Value).Handle;
        using var content = new MemoryStream();
        byte[] buffer = new byte[10_000];
        while (Assert.IsType<BytesRead>((await handle.ReadAsync(buffer, Token)).Value).Count is var count and > 0)
        {
            await content.WriteAsync(buffer.AsMemory(0, count), Token);
        }

        return content.ToArray();
    }

    private IFileSystemProvider Reader(string suffix) => suffix switch
    {
        ".zip" => new ZipFileSystem(new ArchiveLookup(_local)),
        ".tar" => new TarFileSystem(new ArchiveLookup(_local)),
        ".tar.gz" => new CompressedTarFileSystem(new ArchiveLookup(_local), CompressedTarFileSystem.GzipScheme, () => new GzipDecoder()),
        _ => new CompressedTarFileSystem(new ArchiveLookup(_local), CompressedTarFileSystem.Bzip2Scheme, ArchivesModule.NewBzip2Decoder),
    };

    private async Task<string> PackAsync(string suffix, IReadOnlyList<(PackEntry Entry, byte[]? Content)> entries)
    {
        await using var output = new MemoryOutput();
        await using (IArchiveWriter writer = Packer(suffix).Create(output))
        {
            foreach ((PackEntry entry, byte[]? content) in entries)
            {
                if (content is null)
                {
                    Assert.IsType<Packed>((await writer.AddDirectoryAsync(entry, Token)).Value);
                    continue;
                }

                await using var source = new BytesContent(content);
                Assert.IsType<Packed>((await writer.AddFileAsync(entry, source, Token)).Value);
            }

            Assert.IsType<Packed>((await writer.FinishAsync(Token)).Value);
        }

        string path = Path.Combine(_folder, "a" + suffix);
        await File.WriteAllBytesAsync(path, output.Bytes, Token);
        return path;
    }
}

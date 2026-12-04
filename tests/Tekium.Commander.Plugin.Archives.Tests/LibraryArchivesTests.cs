using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.FileSystem;
using Tekium.Commander.Plugin.Archives.Library;
using Xunit;
using static Tekium.Commander.Plugin.Archives.Tests.FixtureArchives;

namespace Tekium.Commander.Plugin.Archives.Tests;

/// <summary>
/// 7z and RAR through the compression library (docs/adr/0043): every coder and both RAR versions read right, in any
/// order, solid or not; a password, a missing volume and damage are results, never exceptions or wrong bytes.
/// </summary>
public sealed class LibraryArchivesTests : IAsyncDisposable
{
    /// <summary>The three files in SharpCompress's test archives, by name: size and CRC-32.</summary>
    private static readonly (string Name, int Size, uint Crc)[] Known =
    [
        ("/тест.txt", 15498, 0x9bd160fa),
        ("/exe/test.exe", 45056, 0xcfb109c8),
        ("/jpg/test.jpg", 40372, 0x088814e3),
    ];

    private readonly IFileSystemProvider _local = new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs());
    private readonly List<IAsyncDisposable> _providers = [];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static TheoryData<string> Readable =>
    [
        "7Zip.solid.7z", "7Zip.nonsolid.7z", "7Zip.PPMd.7z", "7Zip.BCJ2.7z",
        "Rar.rar", "Rar5.rar", "Rar.solid.rar", "Rar5.solid.rar",
    ];

    public async ValueTask DisposeAsync()
    {
        foreach (IAsyncDisposable provider in _providers)
        {
            await provider.DisposeAsync();
        }
    }

    [Theory]
    [MemberData(nameof(Readable))]
    public async Task EveryFileReadsRightInListedOrderAndBackwards(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        string archive = PathOf(name);
        IFileSystemProvider reader = Reader(name);

        string[] root = await ListAsync(reader, archive, "/");
        Assert.Contains("тест.txt:File:15498", root);
        Assert.Contains("exe:Directory:0", root);
        Assert.Equal(["test.exe:File:45056"], await ListAsync(reader, archive, "/exe"));

        foreach ((string file, int size, uint crc) in Known.Concat(Known.Reverse()).Concat(Known))
        {
            byte[] content = await ReadAsync(reader, archive, file);
            Assert.Equal((size, crc), (content.Length, Crc(content)));
        }
    }

    [Theory]
    [MemberData(nameof(Readable))]
    public async Task AFileLeftHalfReadDoesNotSpoilTheNext(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        string archive = PathOf(name);
        IFileSystemProvider reader = Reader(name);
        await ListAsync(reader, archive, "/");

        foreach ((string file, _, _) in Known)
        {
            await TryReadAsync(reader, archive, file, stopAfter: 7_000);
        }

        foreach ((string file, int size, uint crc) in Known)
        {
            byte[] content = await ReadAsync(reader, archive, file);
            Assert.Equal((size, crc), (content.Length, Crc(content)));
        }
    }

    [Theory]
    [InlineData("7Zip.encryptedFiles.7z")]
    [InlineData("Rar5.encrypted_filesOnly.rar")]
    public async Task AnEncryptedFileIsListedAndSaysSoWhenOpened(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        string archive = PathOf(name);
        IFileSystemProvider reader = Reader(name);

        Assert.Contains("тест.txt:File:15498", await ListAsync(reader, archive, "/"));
        (byte[]? content, object? failure) = await TryReadAsync(reader, archive, "/тест.txt");

        Assert.Null(content);
        Assert.Equal(UnreadableReason.Encrypted, Assert.IsType<Unreadable>(failure).Reason);
    }

    [Theory]
    [InlineData("Rar.Encrypted.rar")]
    [InlineData("hidden.7z")]
    public async Task AnArchiveWithEncryptedNamesCannotBeListedAndSaysWhy(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        IFileSystemProvider reader = Reader(name);

        ListResult listed = await reader.ListAsync(At(reader, PathOf(name), "/"), Token);

        Assert.Equal(UnreadableReason.Encrypted, Assert.IsType<Unreadable>(listed.Value).Reason);
    }

    [Fact]
    public async Task OneVolumeOfAMultiVolumeArchiveIsUnsupported()
    {
        IFileSystemProvider reader = Reader("x.rar");

        ListResult listed = await reader.ListAsync(At(reader, PathOf("Rar.multi.part01.rar"), "/"), Token);

        Assert.Equal(UnreadableReason.Unsupported, Assert.IsType<Unreadable>(listed.Value).Reason);
    }

    [Fact]
    public async Task A7zFromLinuxKeepsItsEmptyFileLinkModesAndTimes()
    {
        string archive = PathOf("made.7z");
        IFileSystemProvider reader = Reader("made.7z");

        Assert.Equal(
            ["empty.txt:File:0", "link:SymbolicLink:9", "notes.txt:File:5", "run.sh:File:18", "sub:Directory:0"],
            await ListAsync(reader, archive, "/"));
        Assert.Equal("hello"u8.ToArray(), await ReadAsync(reader, archive, "/notes.txt"));
        Assert.Empty(await ReadAsync(reader, archive, "/empty.txt"));
        Assert.Equal(20_000, (await ReadAsync(reader, archive, "/sub/data.txt")).Length);
        Assert.IsType<NotAFile>((await reader.OpenReadAsync(At(reader, archive, "/link"), Token)).Value);   // listed, never followed

        EntrySnapshot run = Assert.IsType<Found>((await reader.StatAsync(At(reader, archive, "/run.sh"), Token)).Value).Entry;
        Assert.Equal(0x1ED, run.UnixMode);
        Assert.Equal(new DateTime(2021, 2, 3, 4, 5, 6, DateTimeKind.Utc).Ticks, run.LastWriteUtcTicks);
        EntrySnapshot notes = Assert.IsType<Found>((await reader.StatAsync(At(reader, archive, "/notes.txt"), Token)).Value).Entry;
        Assert.Equal(0x1A0, notes.UnixMode);
    }

    [Fact]
    public async Task ReadingASolidBlockInOrderDecodesItOnceNotOncePerFile()
    {
        string archive = PathOf("many.7z");
        long archiveLength = new FileInfo(archive).Length;
        var counted = new CountingReads(_local);
#pragma warning disable CA2000 // Track owns it: disposed with the test.
        var reader = Track(new SevenZipFileSystem(new ArchiveLookup(counted)));
#pragma warning restore CA2000
        await ListAsync(reader, archive, "/");
        long listed = counted.Requested;

        for (int i = 1; i <= 20; i++)
        {
            Assert.Equal(16_000, (await ReadAsync(reader, archive, $"/f{i:00}.txt")).Length);
        }

        // Once per file would read the block about ten times over; once, about its size, in 64 KB reads.
        Assert.InRange(counted.Requested - listed, 0, archiveLength + (3 * 64 * 1024));

        for (int i = 20; i >= 1; i -= 7)
        {
            Assert.Equal(16_000, (await ReadAsync(reader, archive, $"/f{i:00}.txt")).Length);   // backwards: from the start again
        }
    }

    [Theory]
    [InlineData("7Zip.solid.7z")]
    [InlineData("7Zip.PPMd.7z")]
    [InlineData("Rar.rar")]
    [InlineData("Rar5.solid.rar")]
    [InlineData("Rar.solid.rar")]
    public async Task DamageAnywhereIsAResultNeverAnExceptionOrAHang(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        byte[] original = await File.ReadAllBytesAsync(PathOf(name), Token);
        string folder = Directory.CreateTempSubdirectory("tekium-damage-").FullName;
        try
        {
            var outcomes = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int trial = 0; trial < 48; trial++)
            {
                byte[] damaged;
                if (trial < 40)
                {
                    damaged = (byte[])original.Clone();
                    int offset = (int)((long)original.Length * trial / 40) + (trial * 7 % 13);
                    damaged[offset] ^= 0x5A;
                }
                else
                {
                    damaged = original[..(original.Length * (trial - 39) / 9)];   // cut short, from an eighth to nearly whole
                }

                string archive = Path.Combine(folder, $"{trial:00}{Path.GetExtension(name)}");
                await File.WriteAllBytesAsync(archive, damaged, Token);
                IFileSystemProvider reader = Reader(name);

                ListResult listed = await reader.ListAsync(At(reader, archive, "/"), Token).AsTask().WaitAsync(TimeSpan.FromSeconds(20), Token);
                string outcome = listed.Value.GetType().Name;
                if (listed.Value is Listed { Listing: var listing })
                {
                    listing.Dispose();
                    foreach ((string file, int size, uint crc) in Known)
                    {
                        (byte[]? content, object? failure) = await TryReadAsync(reader, archive, file).WaitAsync(TimeSpan.FromSeconds(20), Token);
                        if (content is not null && content.Length == size)
                        {
                            Assert.Equal(crc, Crc(content));   // never wrong bytes passed off as the file
                        }

                        outcome += "," + (failure?.GetType().Name ?? "read");
                    }
                }

                outcomes[outcome] = outcomes.GetValueOrDefault(outcome) + 1;
            }

            TestContext.Current.SendDiagnosticMessage(string.Join("; ", outcomes.Select(o => $"{o.Key} x{o.Value}")));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private T Track<T>(T provider)
        where T : IFileSystemProvider, IAsyncDisposable
    {
        _providers.Add(provider);
        return provider;
    }

#pragma warning disable CA2000 // Track owns them: disposed with the test.
    private IFileSystemProvider Reader(string name) =>
        name.EndsWith(".7z", StringComparison.Ordinal)
            ? Track(new SevenZipFileSystem(new ArchiveLookup(_local)))
            : Track(new RarFileSystem(new ArchiveLookup(_local)));
#pragma warning restore CA2000
}

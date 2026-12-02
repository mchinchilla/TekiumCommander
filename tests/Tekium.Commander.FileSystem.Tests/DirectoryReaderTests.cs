using System.Runtime.Versioning;
using System.Text;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Listing;
using Xunit;

namespace Tekium.Commander.FileSystem.Tests;

/// <summary>Integration: real directories, real syscalls. Runs on all three OS in CI (PLAN.md §6).</summary>
public sealed class DirectoryReaderTests
{
    public static TheoryData<string> AllReaders => Readers.All();

    [Theory]
    [MemberData(nameof(AllReaders))]
    public void ListsFilesAndDirectoriesWithMetadata(string reader)
    {
        using var temp = new TempDirectory();
        string file = temp.File("data.bin", 1234);
        var stamp = new DateTime(2024, 5, 6, 7, 8, 9, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(file, stamp);
        temp.Directory("sub");

        using DirectoryListing listing = ListOk(reader, temp.Path);

        Assert.Equal(2, listing.Count);
        FileEntry data = Find(listing, "data.bin");
        Assert.Equal(FileEntryKind.File, data.Kind);
        Assert.Equal(1234, data.Size);
        Assert.Equal(stamp, data.LastWriteTimeUtc);
        FileEntry sub = Find(listing, "sub");
        Assert.Equal(FileEntryKind.Directory, sub.Kind);
        Assert.True(sub.IsDirectory);
        Assert.Equal(0, sub.Size);
    }

    [Theory]
    [MemberData(nameof(AllReaders))]
    public void EmptyDirectoryIsListedWithNoEntries(string reader)
    {
        using var temp = new TempDirectory();
        using DirectoryListing listing = ListOk(reader, temp.Path);
        Assert.Equal(0, listing.Count);
    }

    [Theory]
    [MemberData(nameof(AllReaders))]
    public void NonAsciiNamesRoundTrip(string reader)
    {
        using var temp = new TempDirectory();
        string[] names = ["año.txt", "報告書.pdf", "🚀.sh", "ñandú"];
        foreach (string name in names)
        {
            temp.File(name);
        }

        using DirectoryListing listing = ListOk(reader, temp.Path);

        // APFS preserves the normalization form it was given; compare normalized to stay FS-agnostic.
        var listed = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < listing.Count; i++)
        {
            listed.Add(listing.GetName(i).Normalize(NormalizationForm.FormC));
        }

        Assert.All(names, name => Assert.Contains(name.Normalize(NormalizationForm.FormC), listed));
    }

    [Theory]
    [MemberData(nameof(AllReaders))]
    public void DotFilesAreHiddenOnUnix(string reader)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Dot prefix does not mean hidden on Windows.");
        using var temp = new TempDirectory();
        temp.File(".secret");
        temp.File("visible");

        using DirectoryListing listing = ListOk(reader, temp.Path);

        Assert.Equal(FileEntryAttributes.Hidden, Find(listing, ".secret").Attributes & FileEntryAttributes.Hidden);
        Assert.Equal(FileEntryAttributes.None, Find(listing, "visible").Attributes & FileEntryAttributes.Hidden);
    }

    [Theory]
    [MemberData(nameof(AllReaders))]
    public void ReadOnlyFilesAreFlagged(string reader)
    {
        using var temp = new TempDirectory();
        string file = temp.File("locked");
        File.SetAttributes(file, FileAttributes.ReadOnly);

        using DirectoryListing listing = ListOk(reader, temp.Path);

        Assert.NotEqual(FileEntryAttributes.None, Find(listing, "locked").Attributes & FileEntryAttributes.ReadOnly);
    }

    [Theory]
    [MemberData(nameof(AllReaders))]
    public void SymbolicLinksAreReportedWithoutFollowing(string reader)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Creating symlinks needs developer mode or admin on Windows.");
        using var temp = new TempDirectory();
        string target = temp.File("target.txt", 10);
        string targetDir = temp.Directory("target-dir");
        File.CreateSymbolicLink(Path.Combine(temp.Path, "to-file"), target);
        File.CreateSymbolicLink(Path.Combine(temp.Path, "to-dir"), targetDir);
        File.CreateSymbolicLink(Path.Combine(temp.Path, "broken"), Path.Combine(temp.Path, "missing"));

        using DirectoryListing listing = ListOk(reader, temp.Path);

        FileEntry toFile = Find(listing, "to-file");
        Assert.Equal(FileEntryKind.SymbolicLink, toFile.Kind);
        Assert.False(toFile.IsDirectory);
        FileEntry toDir = Find(listing, "to-dir");
        Assert.Equal(FileEntryKind.SymbolicLink, toDir.Kind);
        Assert.True(toDir.IsDirectory);
        FileEntry broken = Find(listing, "broken");
        Assert.Equal(FileEntryKind.SymbolicLink, broken.Kind);
        Assert.False(broken.IsDirectory);
    }

    [Theory]
    [MemberData(nameof(AllReaders))]
    public void MissingDirectoryIsNotFound(string reader)
    {
        using var temp = new TempDirectory();
        VfsPath path = VfsPath.Local(Path.Combine(temp.Path, "nope"));

        ListResult result = Readers.Create(reader).Read(path, CancellationToken.None);

        Assert.Equal(new NotFound(path), Assert.IsType<NotFound>(result.Value));
    }

    [Theory]
    [MemberData(nameof(AllReaders))]
    public void FileIsNotADirectory(string reader)
    {
        using var temp = new TempDirectory();
        VfsPath path = VfsPath.Local(temp.File("plain.txt"));

        ListResult result = Readers.Create(reader).Read(path, CancellationToken.None);

        Assert.IsType<NotADirectory>(result.Value);
    }

    [Theory]
    [MemberData(nameof(AllReaders))]
    [UnsupportedOSPlatform("windows")]
    public void UnreadableDirectoryIsDenied(string reader)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Needs ACL setup on Windows; covered when CI runs there.");
        Assert.SkipWhen(Environment.UserName == "root", "root bypasses permission bits.");
        using var temp = new TempDirectory();
        string locked = temp.Directory("locked");
        temp.Lock(locked);

        ListResult result = Readers.Create(reader).Read(VfsPath.Local(locked), CancellationToken.None);

        Assert.IsType<Denied>(result.Value);
    }

    [Theory]
    [MemberData(nameof(AllReaders))]
    public void CancelledTokenYieldsCancelled(string reader)
    {
        using var temp = new TempDirectory();
        temp.File("a");
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        ListResult result = Readers.Create(reader).Read(VfsPath.Local(temp.Path), cts.Token);

        Assert.IsType<Cancelled>(result.Value);
    }

    [Fact]
    public void BulkReaderMatchesTheEnumerator()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "The bulk reader exists only on macOS.");
        using var temp = new TempDirectory();
        for (int i = 0; i < 3000; i++)
        {
            temp.File($"f{i:D5}-{new string('z', i % 40)}.dat", i % 97);
        }

        temp.Directory("d1");
        File.CreateSymbolicLink(Path.Combine(temp.Path, "link"), temp.Path);

        using DirectoryListing bulk = ListOk("bulk", temp.Path);
        using DirectoryListing portable = ListOk("enumerator", temp.Path);

        Assert.Equal(Snapshot(portable), Snapshot(bulk));
    }

    private static DirectoryListing ListOk(string reader, string path)
    {
        ListResult result = Readers.Create(reader).Read(VfsPath.Local(path), CancellationToken.None);
        return Assert.IsType<Listed>(result.Value).Listing;
    }

    private static FileEntry Find(DirectoryListing listing, string name)
    {
        for (int i = 0; i < listing.Count; i++)
        {
            if (listing.GetName(i) == name)
            {
                return listing[i];
            }
        }

        Assert.Fail($"'{name}' not listed.");
        return default;
    }

    private static SortedDictionary<string, (FileEntryKind, long, long, FileEntryAttributes, bool)> Snapshot(DirectoryListing listing)
    {
        var result = new SortedDictionary<string, (FileEntryKind, long, long, FileEntryAttributes, bool)>(StringComparer.Ordinal);
        for (int i = 0; i < listing.Count; i++)
        {
            FileEntry e = listing[i];
            result.Add(listing.GetName(i), (e.Kind, e.Size, e.LastWriteUtcTicks, e.Attributes, e.IsDirectory));
        }

        return result;
    }
}

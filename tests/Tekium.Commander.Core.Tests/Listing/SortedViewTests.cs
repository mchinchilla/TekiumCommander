using System.Globalization;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Core.Listing;
using Xunit;

namespace Tekium.Commander.Core.Tests.Listing;

public sealed class SortedViewTests
{
    private static readonly CompareInfo Spanish = CultureInfo.GetCultureInfo("es-ES").CompareInfo;

    [Fact]
    public void DirectoriesComeFirstThenNamesInNaturalOrder()
    {
        using DirectoryListing listing = Build(
            F("file10.txt"), F("file2.txt"), D("zeta"), F("File1.txt"), D("alpha"));

        Assert.Equal(["alpha", "zeta", "File1.txt", "file2.txt", "file10.txt"], Names(listing, SortSpec.ByName));
    }

    [Fact]
    public void DescendingKeepsDirectoriesFirst()
    {
        using DirectoryListing listing = Build(F("a"), F("b"), D("x"), D("y"));

        Assert.Equal(["y", "x", "b", "a"], Names(listing, new SortSpec(SortColumn.Name, Descending: true)));
    }

    [Fact]
    public void SpanishCollationPutsEnyeAfterEne()
    {
        using DirectoryListing listing = Build(F("ñu"), F("oso"), F("nube"));

        Assert.Equal(["nube", "ñu", "oso"], Names(listing, SortSpec.ByName));
    }

    [Fact]
    public void BySizeThenName()
    {
        using DirectoryListing listing = Build(F("b", size: 10), F("a", size: 10), F("c", size: 5), D("dir"));

        Assert.Equal(["dir", "c", "a", "b"], Names(listing, new SortSpec(SortColumn.Size, false)));
        Assert.Equal(["dir", "a", "b", "c"], Names(listing, new SortSpec(SortColumn.Size, true)));
    }

    [Fact]
    public void ByModifiedThenName()
    {
        using DirectoryListing listing = Build(F("new", ticks: 300), F("old", ticks: 100), F("mid", ticks: 200));

        Assert.Equal(["old", "mid", "new"], Names(listing, new SortSpec(SortColumn.Modified, false)));
    }

    [Fact]
    public void ByExtensionThenName()
    {
        using DirectoryListing listing = Build(F("b.txt"), F("a.zip"), F("c.pdf"), F("README"), F("a.txt"));

        Assert.Equal(["README", "c.pdf", "a.txt", "b.txt", "a.zip"], Names(listing, new SortSpec(SortColumn.Extension, false)));
    }

    [Fact]
    public void HiddenEntriesAreFilteredUnlessShown()
    {
        using DirectoryListing listing = Build(F(".secret", hidden: true), F("visible"));

        Assert.Equal(["visible"], Names(listing, SortSpec.ByName, ViewFilter.Default));
        Assert.Equal([".secret", "visible"], Names(listing, SortSpec.ByName, ViewFilter.Default with { ShowHidden = true }));
    }

    [Fact]
    public void PatternFiltersFilesButNotDirectories()
    {
        using DirectoryListing listing = Build(F("a.cs"), F("b.txt"), D("src"));

        Assert.Equal(["src", "a.cs"], Names(listing, SortSpec.ByName, ViewFilter.Default with { Pattern = NamePattern.Parse("*.cs") }));
    }

    [Fact]
    public void FindsTheViewPositionOfAName()
    {
        using DirectoryListing listing = Build(F("b"), F("a"), D("d"));
        using SortedView view = SortedView.Create(listing, SortSpec.ByName, ViewFilter.Default, Spanish);

        Assert.Equal(2, view.IndexOfName("b"));
        Assert.Equal(-1, view.IndexOfName("zz"));
    }

    [Fact]
    public void GivesTheNameAtAViewPositionWithoutAllocating()
    {
        using DirectoryListing listing = Build(F("b"), F("a"), D("d"));
        using SortedView view = SortedView.Create(listing, SortSpec.ByName, ViewFilter.Default, Spanish);

        Assert.Equal("d", view.NameAt(0).ToString());
        Assert.Equal("a", view.NameAt(1).ToString());
        Assert.Equal("b", view.NameAt(2).ToString());
    }

    [Fact]
    public void LargeListingMatchesAReferenceSort()
    {
        // Large enough to take the parallel path and cross key-buffer growth.
        const int count = 20_000;
        var specs = new (string Name, bool Dir)[count];
        for (int i = 0; i < count; i++)
        {
            uint h = (uint)i * 2654435761u;
            specs[i] = ($"n{h % 997}-{(h >> 10) % 31}x{new string('é', (int)(h % 7))}{i}", h % 13 == 0);
        }

        using DirectoryListing listing = Build([.. specs.Select(s => s.Dir ? D(s.Name) : F(s.Name))]);
        string[] expected = [.. specs
            .OrderBy(s => s.Dir ? 0 : 1)
            .ThenBy(s => s.Name, Comparer<string>.Create((a, b) => Spanish.Compare(a, b, SortedView.NameOptions)))
            .Select(s => s.Name)];

        Assert.Equal(expected, Names(listing, SortSpec.ByName));
    }

    private static string[] Names(DirectoryListing listing, SortSpec spec, ViewFilter? filter = null)
    {
        using SortedView view = SortedView.Create(listing, spec, filter ?? ViewFilter.Default with { ShowHidden = true }, Spanish);
        var names = new string[view.Count];
        for (int i = 0; i < view.Count; i++)
        {
            names[i] = listing.GetName(view.ListingIndex(i));
        }

        return names;
    }

    private static Entry F(string name, long size = 0, long ticks = 0, bool hidden = false) =>
        new(name, FileEntryKind.File, hidden ? FileEntryAttributes.Hidden : FileEntryAttributes.None, size, ticks);

    private static Entry D(string name) => new(name, FileEntryKind.Directory, FileEntryAttributes.None, 0, 0);

    private static DirectoryListing Build(params Entry[] entries)
    {
        using var builder = new DirectoryListingBuilder();
        foreach (Entry e in entries)
        {
            builder.Add(e.Name.AsSpan(), e.Kind, e.Attributes, e.Size, e.Ticks);
        }

        return builder.Build(VfsPath.Local("/t"));
    }

    private readonly record struct Entry(string Name, FileEntryKind Kind, FileEntryAttributes Attributes, long Size, long Ticks);
}

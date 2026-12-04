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
    public void ACompressedTarSortsUnderItsWholeExtension()
    {
        // "tar.gz", not "gz": it goes after a plain .gz and before .txt, as the panel shows it.
        using DirectoryListing listing = Build(F("b.txt"), F("z.gz"), F("a.tar.gz"));

        Assert.Equal(["z.gz", "a.tar.gz", "b.txt"], Names(listing, new SortSpec(SortColumn.Extension, false)));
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

    [Theory]
    [InlineData("b", 0, "beta")]         // folders come first in the view
    [InlineData("BRA", 0, "bravo.txt")]  // case does not matter
    [InlineData("bravo.t", 0, "bravo.txt")]
    [InlineData("b", 2, "bravo.txt")]    // from the start row on
    [InlineData("b", 4, "beta")]         // wraps around
    [InlineData("eco", 0, "école")]      // accents do not matter
    [InlineData("file1", 0, "file10")]   // a prefix of the name, not of its number
    public void FindsTheFirstNameStartingWithThePrefix(string prefix, int start, string expected)
    {
        using DirectoryListing listing = Build(D("beta"), F("alpha.txt"), F("bravo.txt"), F("école"), F("file10"), F("zulu"));
        using SortedView view = SortedView.Create(listing, SortSpec.ByName, ViewFilter.Default, Spanish);

        int found = view.FindByPrefix(prefix, start);

        Assert.Equal(expected, listing.GetName(view.ListingIndex(found)));
    }

    [Fact]
    public void NoMatchIsMinusOne()
    {
        using DirectoryListing listing = Build(F("alpha"), F("bravo"));
        using SortedView view = SortedView.Create(listing, SortSpec.ByName, ViewFilter.Default, Spanish);

        Assert.Equal(-1, view.FindByPrefix("c", 0));
    }

    [Fact]
    public void InSpanishEnyeIsItsOwnLetter()
    {
        using DirectoryListing listing = Build(F("ñu"), F("nube"));
        using SortedView view = SortedView.Create(listing, SortSpec.ByName, ViewFilter.Default, Spanish);
        using SortedView english = SortedView.Create(listing, SortSpec.ByName, ViewFilter.Default, CultureInfo.GetCultureInfo("en-US").CompareInfo);

        // The view is "nube", "ñu". Starting on "ñu", "nu" wraps back to "nube" instead of taking "ñu".
        Assert.Equal(1, view.FindByPrefix("ñ", 0));
        Assert.Equal(0, view.FindByPrefix("nu", 1));
        // In English it is an n with a mark, which the search ignores like any accent.
        Assert.Equal(1, english.FindByPrefix("nu", 1));
    }

    [Theory]
    [InlineData("\u00AD")]          // soft hyphen alone
    [InlineData("\u0301")]          // a combining mark alone
    [InlineData("")]
    public void APrefixThatWeighsNothingMatchesNothing(string prefix)
    {
        using DirectoryListing listing = Build(F("alpha"), F("bravo"));
        using SortedView view = SortedView.Create(listing, SortSpec.ByName, ViewFilter.Default, Spanish);

        Assert.Equal(-1, view.FindByPrefix(prefix, 0));
    }

    /// <summary>
    /// The sort-key lead byte only skips names that cannot match: the result is always the one a plain culture-aware
    /// scan finds, also where letters contract (Danish aa, Czech ch), vary only by a mark (Finnish v and w), have
    /// their own case rules (Turkish dotted i) or come in two kana.
    /// </summary>
    [Theory]
    [InlineData("da-DK")]
    [InlineData("cs-CZ")]
    [InlineData("fi-FI")]
    [InlineData("tr-TR")]
    [InlineData("ja-JP")]
    [InlineData("es-ES")]
    [InlineData("en-US")]
    public void FindsWhatAPlainScanFinds(string culture)
    {
        CompareInfo compare = CultureInfo.GetCultureInfo(culture).CompareInfo;
        string[] names =
        [
            "aase", "Ålborg", "ab", "chata", "cesta", "hrad", "vesi", "Wanha", "wc", "İstanbul", "ılık", "Ilgaz", "iç",
            "ｆｕｌｌ", "full", "カタカナ", "かたかな", "ñu", "nube", "école", "Eco", "file10", "file2", "1abc", "١٢", "-dash",
            "\u00ADsoft", "e\u0301t\u00E9", "Æble", "aeble", "straße", "STRASSE", "ǆungla", "ǅ", "ŉ", "Œuvre", "oeuvre",
        ];
        string[] prefixes =
        [
            "a", "aa", "å", "Å", "c", "ch", "h", "v", "w", "W", "i", "I", "İ", "ı", "ｆ", "f", "full", "カ", "か", "n",
            "ñ", "e", "é", "file1", "1", "١", "-", "s", "e\u0301", "æ", "ae", "stras", "STRAß", "d", "ǆ", "œ", "oe",
        ];
        Entry[] entries = new Entry[names.Length];
        for (int i = 0; i < names.Length; i++)
        {
            entries[i] = F(names[i]);
        }

        using DirectoryListing listing = Build(entries);
        using SortedView view = SortedView.Create(listing, SortSpec.ByName, ViewFilter.Default, compare);
        var wrong = new List<string>();
        foreach (string prefix in prefixes)
        {
            for (int start = 0; start < view.Count; start++)
            {
                int expected = -1;
                for (int step = 0; step < view.Count && expected < 0; step++)
                {
                    int row = (start + step) % view.Count;
                    if (compare.IsPrefix(listing.GetName(view.ListingIndex(row)), prefix, SortedView.PrefixOptions))
                    {
                        expected = row;
                    }
                }

                int found = view.FindByPrefix(prefix, start);
                if (found != expected)
                {
                    wrong.Add($"'{prefix}' from {start}: {found}, not {expected}");
                }
            }
        }

        Assert.Empty(wrong);
    }

    [Fact]
    public void ALargeViewFindsTheFirstMatchInSearchOrder()
    {
        // Above the serial limit the search is split across cores: the earliest match in search order still wins.
        var entries = new Entry[20_000];
        for (int i = 0; i < entries.Length; i++)
        {
            entries[i] = F($"name{i:D5}");
        }

        using DirectoryListing listing = Build(entries);
        using SortedView view = SortedView.Create(listing, SortSpec.ByName, ViewFilter.Default, Spanish);

        Assert.Equal(12_345, view.FindByPrefix("name1", 12_345));
        Assert.Equal(19_999, view.FindByPrefix("name19999", 15_000));
        Assert.Equal(10_000, view.FindByPrefix("name1", 0));
        Assert.Equal(0, view.FindByPrefix("name0", 15_000));   // wraps around
        Assert.Equal(-1, view.FindByPrefix("namez", 0));
    }

    [Fact]
    public void AnEmptyViewFindsNothing()
    {
        using DirectoryListing listing = Build();
        using SortedView view = SortedView.Create(listing, SortSpec.ByName, ViewFilter.Default, Spanish);

        Assert.Equal(-1, view.FindByPrefix("a", 0));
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

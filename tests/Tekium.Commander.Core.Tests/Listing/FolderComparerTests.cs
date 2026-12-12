using System.Globalization;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Core.Listing;
using Xunit;

namespace Tekium.Commander.Core.Tests.Listing;

public sealed class FolderComparerTests
{
    private static readonly CompareInfo Spanish = CultureInfo.GetCultureInfo("es-ES").CompareInfo;
    private const long Second = TimeSpan.TicksPerSecond;
    private const long Base = 638_000_000_000_000_000;

    [Fact]
    public void AFileOnOneSideOnlyIsMarkedThere()
    {
        using Side left = new(F("a.txt"), F("only-left.txt"));
        using Side right = new(F("a.txt"), F("only-right.txt"));

        FolderComparison result = Compare(left, right);

        Assert.Equal(["only-left.txt"], left.Marked(result.LeftMarks));
        Assert.Equal(["only-right.txt"], right.Marked(result.RightMarks));
        Assert.Equal(1, result.OnlyLeft);
        Assert.Equal(1, result.OnlyRight);
        Assert.Equal(1, result.Same);
    }

    [Fact]
    public void TheNewerOfTwoIsMarkedWhateverTheSizes()
    {
        using Side left = new(F("a.txt", size: 10, ticks: Base + 10 * Second), F("b.txt", size: 10, ticks: Base));
        using Side right = new(F("a.txt", size: 99, ticks: Base), F("b.txt", size: 1, ticks: Base + 60 * Second));

        FolderComparison result = Compare(left, right);

        Assert.Equal(["a.txt"], left.Marked(result.LeftMarks));
        Assert.Equal(["b.txt"], right.Marked(result.RightMarks));
        Assert.Equal(1, result.NewerLeft);
        Assert.Equal(1, result.NewerRight);
    }

    [Fact]
    public void TimesWithinTwoSecondsAreTheSame()
    {
        // FAT and zip keep the time in 2-second steps, SFTP in seconds: a copy must not look newer.
        using Side left = new(F("a.txt", size: 5, ticks: Base + 2 * Second), F("b.txt", size: 5, ticks: Base + 1));
        using Side right = new(F("a.txt", size: 5, ticks: Base), F("b.txt", size: 5, ticks: Base + 3 * Second));

        FolderComparison result = Compare(left, right);

        Assert.Empty(left.Marked(result.LeftMarks));
        Assert.Equal(["b.txt"], right.Marked(result.RightMarks));
        Assert.Equal(1, result.Same);
        Assert.Equal(1, result.NewerRight);
    }

    [Fact]
    public void SameTimeAndDifferentSizesMarkBoth()
    {
        using Side left = new(F("a.txt", size: 5, ticks: Base));
        using Side right = new(F("a.txt", size: 6, ticks: Base + Second));

        FolderComparison result = Compare(left, right);

        Assert.Equal(["a.txt"], left.Marked(result.LeftMarks));
        Assert.Equal(["a.txt"], right.Marked(result.RightMarks));
        Assert.Equal(1, result.SizeDiffers);
    }

    [Fact]
    public void ByContentPairsOfTheSameSizeAreLeftToReadAndNotMarked()
    {
        using Side left = new(
            F("a", size: 5, ticks: Base + 60 * Second), F("b", size: 5, ticks: Base), F("c", size: 5, ticks: Base), F("d", size: 4), F("only"));
        using Side right = new(F("a", size: 5, ticks: Base), F("b", size: 5, ticks: Base + 60 * Second), F("c", size: 5, ticks: Base), F("d", size: 9));

        FolderComparison result = Compare(left, right, byContent: true);

        Assert.Equal(["d", "only"], left.Marked(result.LeftMarks));   // another size, or one side only: no need to read
        Assert.Equal(["d"], right.Marked(result.RightMarks));
        Assert.Equal(
            [("a", "a", 1), ("b", "b", -1), ("c", "c", 0)],
            result.Unsure.Select(p => (left.View.NameAt(p.Left).ToString(), right.View.NameAt(p.Right).ToString(), p.Newer)));
        Assert.Equal(0, result.Same);
        Assert.Equal(0, result.NewerLeft + result.NewerRight);
    }

    [Fact]
    public void WithoutContentNothingIsLeftToRead()
    {
        using Side left = new(F("a", size: 5));
        using Side right = new(F("a", size: 5));

        Assert.Empty(Compare(left, right).Unsure);
    }

    [Theory]
    [InlineData(1, true, false)]
    [InlineData(-1, false, true)]
    [InlineData(0, true, true)]
    public void AReadPairThatDiffersIsMarkedByTheSameRule(int newer, bool leftMarked, bool rightMarked)
    {
        Assert.Equal((leftMarked, rightMarked), FolderComparer.MarksOf(newer));
    }

    [Fact]
    public void FoldersAreNeverMarked()
    {
        using Side left = new(D("both"), D("only-left"), F("x"));
        using Side right = new(D("both"), D("only-right"), F("x"));

        FolderComparison result = Compare(left, right);

        Assert.Empty(left.Marked(result.LeftMarks));
        Assert.Empty(right.Marked(result.RightMarks));
        Assert.Equal(0, result.OnlyLeft + result.OnlyRight);
    }

    [Fact]
    public void AFileFacingAFolderOfTheSameNameIsOnOneSide()
    {
        using Side left = new(F("build"));
        using Side right = new(D("build"));

        FolderComparison result = Compare(left, right);

        Assert.Equal(["build"], left.Marked(result.LeftMarks));
        Assert.Empty(right.Marked(result.RightMarks));
        Assert.Equal(1, result.OnlyLeft);
    }

    [Fact]
    public void NamesMatchExactlyAsTheSameNameDoesForCompareByContent()
    {
        using Side left = new(F("Readme.md"));
        using Side right = new(F("README.md"));

        FolderComparison result = Compare(left, right);

        Assert.Equal(["Readme.md"], left.Marked(result.LeftMarks));
        Assert.Equal(["README.md"], right.Marked(result.RightMarks));
    }

    [Fact]
    public void ADecomposedNameIsTheSameAsItsPrecomposedTwin()
    {
        // HFS+ kept names decomposed (n + combining tilde); a Linux server or a zip carries them precomposed.
        using Side left = new(F("an\u0303o.txt", size: 3), F("cafe\u0301", size: 1));
        using Side right = new(F("a\u00f1o.txt", size: 3), F("caf\u00e9", size: 1), F("zeta", size: 1));

        FolderComparison result = Compare(left, right);

        Assert.Empty(left.Marked(result.LeftMarks));
        Assert.Equal(["zeta"], right.Marked(result.RightMarks));
        Assert.Equal(2, result.Same);
    }

    [Fact]
    public void OnlyWhatTheViewShowsIsCompared()
    {
        // A hidden file the left panel does not show is not there for the comparison: the right one is one-sided.
        using Side left = new(ViewFilter.Default, F(".env", hidden: true), F("a"));
        using Side right = new(ViewFilter.Default with { ShowHidden = true }, F(".env"), F("a"));

        FolderComparison result = Compare(left, right);

        Assert.Empty(left.Marked(result.LeftMarks));
        Assert.Equal([".env"], right.Marked(result.RightMarks));
    }

    [Fact]
    public void MarksFollowViewPositionsWhateverTheSort()
    {
        using Side left = new(SortSpec.ByName, F("c", ticks: Base + 9 * Second), F("a"), F("b"));
        using Side right = new(new SortSpec(SortColumn.Name, Descending: true), F("a"), F("b"), F("c"));

        FolderComparison result = Compare(left, right);

        Assert.Equal([false, false, true], result.LeftMarks);
        Assert.Equal(["c"], left.Marked(result.LeftMarks));
        Assert.Empty(right.Marked(result.RightMarks));
    }

    [Fact]
    public void EmptyFoldersAreTheSame()
    {
        using Side left = new();
        using Side right = new();

        FolderComparison result = Compare(left, right);

        Assert.Empty(result.LeftMarks);
        Assert.Empty(result.RightMarks);
        Assert.False(result.Differs);
    }

    [Fact]
    public void IdenticalFoldersDoNotDiffer()
    {
        using Side left = new(F("a", size: 1, ticks: Base), F("b", size: 2, ticks: Base), D("d"));
        using Side right = new(F("b", size: 2, ticks: Base), F("a", size: 1, ticks: Base), D("d"));

        FolderComparison result = Compare(left, right);

        Assert.False(result.Differs);
        Assert.Equal(2, result.Same);
    }

    [Fact]
    public void ManyNamesPairUp()
    {
        Entry[] leftEntries = new Entry[5000];
        Entry[] rightEntries = new Entry[5000];
        for (int i = 0; i < 5000; i++)
        {
            leftEntries[i] = F("file" + i.ToString(CultureInfo.InvariantCulture), size: i, ticks: Base);
            int j = 4999 - i;
            rightEntries[i] = F("file" + (j + 1).ToString(CultureInfo.InvariantCulture), size: j + 1, ticks: Base);
        }

        using Side left = new(leftEntries);
        using Side right = new(rightEntries);

        FolderComparison result = Compare(left, right);

        Assert.Equal(["file0"], left.Marked(result.LeftMarks));
        Assert.Equal(["file5000"], right.Marked(result.RightMarks));
        Assert.Equal(4999, result.Same);
    }

    private static FolderComparison Compare(Side left, Side right, bool byContent = false) =>
        FolderComparer.Compare(left.Listing, left.View, right.Listing, right.View, byContent);

    private static Entry F(string name, long size = 0, long ticks = Base, bool hidden = false) =>
        new(name, FileEntryKind.File, hidden ? FileEntryAttributes.Hidden : FileEntryAttributes.None, size, ticks);

    private static Entry D(string name) => new(name, FileEntryKind.Directory, FileEntryAttributes.None, 0, Base);

    private readonly record struct Entry(string Name, FileEntryKind Kind, FileEntryAttributes Attributes, long Size, long Ticks);

    private sealed class Side : IDisposable
    {
        public Side(params Entry[] entries)
            : this(SortSpec.ByName, ViewFilter.Default with { ShowHidden = true }, entries)
        {
        }

        public Side(ViewFilter filter, params Entry[] entries)
            : this(SortSpec.ByName, filter, entries)
        {
        }

        public Side(SortSpec sort, params Entry[] entries)
            : this(sort, ViewFilter.Default with { ShowHidden = true }, entries)
        {
        }

        private Side(SortSpec sort, ViewFilter filter, Entry[] entries)
        {
            using var builder = new DirectoryListingBuilder();
            foreach (Entry e in entries)
            {
                builder.Add(e.Name.AsSpan(), e.Kind, e.Attributes, e.Size, e.Ticks);
            }

            Listing = builder.Build(VfsPath.Local("/t"));
            View = SortedView.Create(Listing, sort, filter, Spanish);
        }

        public DirectoryListing Listing { get; }

        public SortedView View { get; }

        public string[] Marked(bool[] marks)
        {
            Assert.Equal(View.Count, marks.Length);
            var names = new List<string>();
            for (int i = 0; i < marks.Length; i++)
            {
                if (marks[i])
                {
                    names.Add(View.NameAt(i).ToString());
                }
            }

            return [.. names];
        }

        public void Dispose()
        {
            View.Dispose();
            Listing.Dispose();
        }
    }
}

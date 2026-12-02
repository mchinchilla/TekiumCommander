using System.Collections;
using System.Globalization;
using Tekium.Commander.App.Panels;
using Tekium.Commander.Core.Listing;
using Xunit;

namespace Tekium.Commander.App.Tests;

public sealed class FileRowCollectionTests
{
    [Fact]
    public void RowsAreCreatedOnDemandAndKeepTheirIdentity()
    {
        using var listing = Listings.Of(1000);
        using var view = SortedView.Create(listing, SortSpec.ByName, ViewFilter.Default, CultureInfo.InvariantCulture.CompareInfo);
        var rows = new FileRowCollection(listing, view, false, Formats.Invariant());

        Assert.Equal(0, rows.MaterializedCount);
        FileRow row = rows[500];
        Assert.Same(row, rows[500]);
        Assert.Equal(1, rows.MaterializedCount);
        Assert.Equal(500, ((IList)rows).IndexOf(row));
    }

    [Fact]
    public void ParentRowComesFirstAndShiftsTheRest()
    {
        using var listing = Listings.With(Listings.Here, "b.txt", "a/");
        using var view = SortedView.Create(listing, SortSpec.ByName, ViewFilter.Default, CultureInfo.InvariantCulture.CompareInfo);
        var rows = new FileRowCollection(listing, view, true, Formats.Invariant());

        Assert.Equal(3, rows.Count);
        Assert.True(rows[0].IsParent);
        Assert.Equal(FileRow.ParentName, rows[0].Name);
        Assert.Equal("a", rows[1].Name);
        Assert.Equal("b", rows[2].Stem);
        Assert.Equal("txt", rows[2].Extension);
        Assert.Equal(2, rows.IndexOfName("b.txt"));
    }

    [Fact]
    public void ForeignRowIsNotFound()
    {
        using var a = Listings.Of(3);
        using var b = Listings.Of(3);
        using var viewA = SortedView.Create(a, SortSpec.ByName, ViewFilter.Default, CultureInfo.InvariantCulture.CompareInfo);
        using var viewB = SortedView.Create(b, SortSpec.ByName, ViewFilter.Default, CultureInfo.InvariantCulture.CompareInfo);
        var rowsA = new FileRowCollection(a, viewA, false, Formats.Invariant());
        var rowsB = new FileRowCollection(b, viewB, false, Formats.Invariant());

        Assert.Equal(-1, ((IList)rowsA).IndexOf(rowsB[1]));
    }

    [Theory]
    [InlineData(0, "0 bytes")]
    [InlineData(1, "1 byte")]
    [InlineData(999, "999 bytes")]
    public void SmallSizesAreBytesWithPlurals(long bytes, string expected) =>
        Assert.Equal(expected, Formats.Invariant().Size(bytes));

    [Fact]
    public void LargeSizesUseTheOsUnitBase()
    {
        string expected = OperatingSystem.IsWindows() ? "1.5 MB" : "1.6 MB";

        Assert.Equal(expected, Formats.Invariant().Size(1_572_864));
    }
}

using Tekium.Commander.App.Panels;
using Xunit;

namespace Tekium.Commander.App.Tests;

public sealed class FileRowCollectionTests
{
    [Fact]
    public void RowsAreCreatedOnDemandAndKeepTheirIdentity()
    {
        using var listing = Listings.Of(1000);
        var rows = new FileRowCollection(listing);

        Assert.Equal(0, rows.MaterializedCount);
        FileRow row = rows[500];
        Assert.Same(row, rows[500]);
        Assert.Equal(1, rows.MaterializedCount);
        Assert.Equal(500, ((System.Collections.IList)rows).IndexOf(row));
    }

    [Fact]
    public void ForeignRowIsNotFound()
    {
        using var a = Listings.Of(3);
        using var b = Listings.Of(3);
        var rowsA = new FileRowCollection(a);
        var rowsB = new FileRowCollection(b);

        Assert.Equal(-1, ((System.Collections.IList)rowsA).IndexOf(rowsB[1]));
    }
}

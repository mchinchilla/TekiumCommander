using Tekium.Commander.Core.Diffing;
using Xunit;

namespace Tekium.Commander.Core.Tests.Diffing;

public sealed class DiffRowsTests
{
    [Fact]
    public void WithoutHunksEveryRowIsTheSameLineOnBothSides()
    {
        var rows = new DiffRows([], 3, 3);

        Assert.Equal(3, rows.Count);
        Assert.Equal(new DiffRow(1, 1, DiffRowKind.Same), rows[1]);
        Assert.Equal(0, rows.Changes);
    }

    [Fact]
    public void AChangedRunPairsItsLinesAndPadsTheShorterSide()
    {
        // left:  a b c d       right: a X Y Z d
        var rows = new DiffRows([new DiffHunk(1, 2, 1, 3)], 4, 5);

        Assert.Equal(
            [
                new DiffRow(0, 0, DiffRowKind.Same),
                new DiffRow(1, 1, DiffRowKind.Changed),
                new DiffRow(2, 2, DiffRowKind.Changed),
                new DiffRow(-1, 3, DiffRowKind.Inserted),
                new DiffRow(3, 4, DiffRowKind.Same),
            ],
            All(rows));
    }

    [Fact]
    public void DeletedAndInsertedRunsAtTheEnds()
    {
        // left: x a b      right: a b y z
        var rows = new DiffRows([new DiffHunk(0, 1, 0, 0), new DiffHunk(3, 0, 2, 2)], 3, 4);

        Assert.Equal(
            [
                new DiffRow(0, -1, DiffRowKind.Deleted),
                new DiffRow(1, 0, DiffRowKind.Same),
                new DiffRow(2, 1, DiffRowKind.Same),
                new DiffRow(-1, 2, DiffRowKind.Inserted),
                new DiffRow(-1, 3, DiffRowKind.Inserted),
            ],
            All(rows));
        Assert.Equal(2, rows.Changes);
    }

    [Fact]
    public void TheLinesOfASideAboveARowCountWhereItHasNone()
    {
        // left:  a b c d       right: a X Y Z d, then W only on the right
        var rows = new DiffRows([new DiffHunk(1, 2, 1, 3), new DiffHunk(4, 0, 5, 1)], 4, 6);
        int[] left = [0, 1, 2, 3, 3, 4];

        for (int row = 0; row < rows.Count; row++)
        {
            Assert.Equal(left[row], rows.LinesAbove(row, left: true));
            Assert.Equal(row, rows.LinesAbove(row, left: false));
        }
    }

    [Fact]
    public void NextAndPreviousGoToTheStartOfEachChange()
    {
        var rows = new DiffRows([new DiffHunk(2, 1, 2, 1), new DiffHunk(6, 2, 6, 0)], 10, 8);

        Assert.Equal(2, rows.NextChange(-1));
        Assert.Equal(2, rows.NextChange(0));
        Assert.Equal(6, rows.NextChange(2));
        Assert.Equal(6, rows.NextChange(3));
        Assert.Equal(-1, rows.NextChange(6));
        Assert.Equal(6, rows.PreviousChange(9));
        Assert.Equal(2, rows.PreviousChange(6));
        Assert.Equal(-1, rows.PreviousChange(2));
    }

    [Fact]
    public void ARowOfAChangeSaysWhichChangeItIs()
    {
        var rows = new DiffRows([new DiffHunk(2, 1, 2, 1), new DiffHunk(6, 2, 6, 0)], 10, 8);

        Assert.Equal(-1, rows.ChangeAt(0));
        Assert.Equal(0, rows.ChangeAt(2));
        Assert.Equal(-1, rows.ChangeAt(3));
        Assert.Equal(1, rows.ChangeAt(7));
    }

    private static DiffRow[] All(DiffRows rows)
    {
        var all = new DiffRow[rows.Count];
        for (int i = 0; i < all.Length; i++)
        {
            all[i] = rows[i];
        }

        return all;
    }
}

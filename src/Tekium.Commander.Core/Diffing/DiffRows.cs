namespace Tekium.Commander.Core.Diffing;

/// <summary>
/// The rows of the side-by-side view (docs/adr/0064), worked out from the hunks on demand: equal lines face each
/// other, and in a run that differs the lines pair up in order, the shorter side padded with empty rows. Holds one
/// number per hunk, never one per row, so a file of millions of lines costs what its changes cost; a row is found by a
/// binary search over the hunks.
/// </summary>
internal sealed class DiffRows
{
    private readonly IReadOnlyList<DiffHunk> _hunks;

    /// <summary>The row each hunk starts at.</summary>
    private readonly int[] _starts;

    public DiffRows(IReadOnlyList<DiffHunk> hunks, int leftLines, int rightLines)
    {
        ArgumentNullException.ThrowIfNull(hunks);
        _hunks = hunks;
        _starts = new int[hunks.Count];
        int row = 0;
        int left = 0;
        for (int i = 0; i < hunks.Count; i++)
        {
            DiffHunk hunk = hunks[i];
            row += hunk.LeftStart - left;   // the equal lines before it
            _starts[i] = row;
            row += Math.Max(hunk.LeftCount, hunk.RightCount);
            left = hunk.LeftStart + hunk.LeftCount;
        }

        Count = row + (leftLines - left);
    }

    /// <summary>Rows in all.</summary>
    public int Count { get; }

    /// <summary>Runs of lines that differ.</summary>
    public int Changes => _hunks.Count;

    public DiffRow this[int row]
    {
        get
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)row, (uint)Count, nameof(row));
            int h = Last(row);
            if (h < 0)
            {
                return new DiffRow(row, row, DiffRowKind.Same);
            }

            DiffHunk hunk = _hunks[h];
            int within = row - _starts[h];
            int size = Math.Max(hunk.LeftCount, hunk.RightCount);
            if (within < size)
            {
                int left = within < hunk.LeftCount ? hunk.LeftStart + within : -1;
                int right = within < hunk.RightCount ? hunk.RightStart + within : -1;
                DiffRowKind kind = left < 0 ? DiffRowKind.Inserted : right < 0 ? DiffRowKind.Deleted : DiffRowKind.Changed;
                return new DiffRow(left, right, kind);
            }

            int after = within - size;
            return new DiffRow(hunk.LeftStart + hunk.LeftCount + after, hunk.RightStart + hunk.RightCount + after, DiffRowKind.Same);
        }
    }

    /// <summary>How many lines of a side are above <paramref name="row"/>: on an empty row, where that side goes on.</summary>
    public int LinesAbove(int row, bool left)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)row, (uint)Count, nameof(row));
        int h = Last(row);
        if (h < 0)
        {
            return row;
        }

        DiffHunk hunk = _hunks[h];
        int within = row - _starts[h];
        int size = Math.Max(hunk.LeftCount, hunk.RightCount);
        (int start, int count) = left ? (hunk.LeftStart, hunk.LeftCount) : (hunk.RightStart, hunk.RightCount);
        return start + Math.Min(within, count) + Math.Max(0, within - size);
    }

    /// <summary>The first row of the first change after <paramref name="row"/>; -1 when there is none.</summary>
    public int NextChange(int row)
    {
        int h = Last(row) + 1;
        return h < _starts.Length ? _starts[h] : -1;
    }

    /// <summary>The first row of the last change that starts before <paramref name="row"/>; -1 when there is none.</summary>
    public int PreviousChange(int row)
    {
        int h = Last(row - 1);
        return h >= 0 ? _starts[h] : -1;
    }

    /// <summary>Which change <paramref name="row"/> is in, from 0; -1 on an equal row.</summary>
    public int ChangeAt(int row)
    {
        int h = Last(row);
        return h >= 0 && row - _starts[h] < Math.Max(_hunks[h].LeftCount, _hunks[h].RightCount) ? h : -1;
    }

    /// <summary>The last hunk starting at or before <paramref name="row"/>; -1 when none does.</summary>
    private int Last(int row)
    {
        int found = Array.BinarySearch(_starts, row);
        return found >= 0 ? found : ~found - 1;
    }
}

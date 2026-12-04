namespace Tekium.Commander.Core.Sheets;

/// <summary>
/// The rows or the columns of a sheet: where each starts and which is at an offset, with a default size and a few that
/// differ (docs/adr/0039 §5). Costs what the differing ones cost, not what the lines cost: a million rows of the
/// default size are one multiplication. Lines past the count keep the default, so the grid can fill the window.
/// </summary>
internal sealed class SheetAxis
{
    private readonly double _default;
    private readonly int[] _first;
    private readonly int[] _last;
    private readonly double[] _size;
    private readonly double[] _start;

    /// <param name="defaultSize">A line's size where none is given; more than 0.</param>
    /// <param name="spans">Lines with their own size, in order, not overlapping.</param>
    /// <param name="count">How many lines hold something.</param>
    public SheetAxis(double defaultSize, IReadOnlyList<AxisSpan> spans, int count)
    {
        ArgumentNullException.ThrowIfNull(spans);
        _default = defaultSize;
        Count = count;
        _first = new int[spans.Count];
        _last = new int[spans.Count];
        _size = new double[spans.Count];
        _start = new double[spans.Count];
        double extra = 0;   // what the spans before add over the default
        for (int i = 0; i < spans.Count; i++)
        {
            AxisSpan span = spans[i];
            _first[i] = span.First;
            _last[i] = span.Last;
            _size[i] = span.Size;
            _start[i] = span.First * defaultSize + extra;
            extra += (span.Last - span.First + 1) * (span.Size - defaultSize);
        }
    }

    public int Count { get; }

    /// <summary>Where the lines that hold something end.</summary>
    public double Length => Start(Count);

    public double DefaultSize => _default;

    /// <summary>Where line <paramref name="index"/> starts.</summary>
    public double Start(int index)
    {
        int span = SpanAtOrBefore(index);
        if (span < 0)
        {
            return index * _default;
        }

        return index <= _last[span]
            ? _start[span] + (index - _first[span]) * _size[span]
            : SpanEnd(span) + (index - _last[span] - 1) * _default;
    }

    public double Size(int index)
    {
        int span = SpanAtOrBefore(index);
        return span >= 0 && index <= _last[span] ? _size[span] : _default;
    }

    /// <summary>The line at <paramref name="offset"/>: the visible one that holds it, from 0; 0 before the first.</summary>
    public int IndexAt(double offset)
    {
        if (offset <= 0)
        {
            return 0;
        }

        // The last span that starts at or before the offset.
        int low = 0;
        int high = _start.Length - 1;
        int span = -1;
        while (low <= high)
        {
            int middle = (low + high) >>> 1;
            if (_start[middle] <= offset)
            {
                span = middle;
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        if (span < 0)
        {
            return (int)(offset / _default);
        }

        double end = SpanEnd(span);
        return offset < end
            ? _first[span] + (int)((offset - _start[span]) / _size[span])
            : _last[span] + 1 + (int)((offset - end) / _default);
    }

    private double SpanEnd(int span) => _start[span] + (_last[span] - _first[span] + 1) * _size[span];

    private int SpanAtOrBefore(int index)
    {
        int low = 0;
        int high = _first.Length - 1;
        int found = -1;
        while (low <= high)
        {
            int middle = (low + high) >>> 1;
            if (_first[middle] <= index)
            {
                found = middle;
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        return found;
    }
}

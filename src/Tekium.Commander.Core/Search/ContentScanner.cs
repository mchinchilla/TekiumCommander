namespace Tekium.Commander.Core.Search;

/// <summary>
/// Looks for the text in one file at a time, fed as it is read (docs/adr/0059). Not thread-safe: one per thread,
/// <see cref="Reset"/> before each file. Allocates nothing per file.
/// </summary>
internal sealed class ContentScanner
{
    private readonly ScanLane[] _lanes;

    internal ContentScanner(ScanLane[] lanes) => _lanes = lanes;

    public void Reset()
    {
        foreach (ScanLane lane in _lanes)
        {
            lane.Reset();
        }
    }

    /// <summary>The next bytes of the file. True once the text is found: the rest need not be read.</summary>
    public bool Push(ReadOnlySpan<byte> bytes)
    {
        foreach (ScanLane lane in _lanes)
        {
            if (lane.Push(bytes, final: false))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The file ended: whatever was held back for the next read is judged now.</summary>
    public bool Finish()
    {
        foreach (ScanLane lane in _lanes)
        {
            if (lane.Push([], final: true))
            {
                return true;
            }
        }

        return false;
    }
}

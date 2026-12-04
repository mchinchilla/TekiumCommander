namespace Tekium.Commander.Plugin.TextViewer;

/// <summary>Finds line breaks in raw bytes of one encoding, without decoding them.</summary>
/// <param name="format">The encoding: a break is a whole code unit equal to U+000A.</param>
internal readonly struct LineScan(TextFormat format)
{
    private readonly int _unit = format.UnitSize;
    private readonly int _bom = format.BomLength;
    private readonly bool _bigEndian = format.IsBigEndian;

    /// <summary>
    /// The first break in <paramref name="bytes"/>, which start at file offset <paramref name="offset"/>; -1 if none.
    /// Returns the index of the unit's first byte; the next line starts one unit later.
    /// </summary>
    public int IndexOfBreak(ReadOnlySpan<byte> bytes, long offset)
    {
        if (_unit == 1)
        {
            return bytes.IndexOf((byte)'\n');
        }

        // Units are aligned to the mark; within a unit the 0x0A byte is the first (little endian) or the last (big).
        int lead = _bigEndian ? _unit - 1 : 0;
        int from = 0;
        while (true)
        {
            int found = bytes[from..].IndexOf((byte)'\n');
            if (found < 0)
            {
                return -1;
            }

            int at = from + found;
            int unitStart = at - lead;
            if (unitStart >= 0 && (offset + unitStart - _bom) % _unit == 0 && unitStart + _unit <= bytes.Length && OthersZero(bytes.Slice(unitStart, _unit), lead))
            {
                return unitStart;
            }

            from = at + 1;
        }
    }

    /// <summary>Bytes of one break.</summary>
    public int BreakLength => _unit;

    private static bool OthersZero(ReadOnlySpan<byte> unit, int lead)
    {
        for (int i = 0; i < unit.Length; i++)
        {
            if (i != lead && unit[i] != 0)
            {
                return false;
            }
        }

        return true;
    }
}

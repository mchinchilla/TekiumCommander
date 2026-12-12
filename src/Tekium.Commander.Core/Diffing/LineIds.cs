namespace Tekium.Commander.Core.Diffing;

/// <summary>
/// Gives each distinct line a number for <see cref="LineDiff"/> (docs/adr/0064): the same text, on either side, the
/// same number. Lines are told apart by a 64-bit FNV-1a hash of their characters, not the randomized
/// <see cref="string.GetHashCode()"/>, and never kept: millions of lines cost one number each, plus one entry per
/// distinct line. Two different lines sharing a hash would show as equal; at 64 bits that is about one chance in
/// 10^7 for a million distinct lines.
/// </summary>
internal sealed class LineIds
{
    private const ulong Offset = 0xcbf29ce484222325;
    private const ulong Prime = 0x100000001b3;

    private readonly Dictionary<ulong, int> _ids = [];
    private int _next;

    /// <summary>The number of <paramref name="line"/>.</summary>
    /// <param name="line">The line, without its line break.</param>
    /// <param name="cut">
    /// The line was cut short when read: two cut lines may differ past the cut, so it gets a number of its own, equal
    /// to no other line.
    /// </param>
    public int Of(ReadOnlySpan<char> line, bool cut)
    {
        if (cut)
        {
            return _next++;
        }

        ulong hash = Hash(line);
        if (!_ids.TryGetValue(hash, out int id))
        {
            id = _next++;
            _ids.Add(hash, id);
        }

        return id;
    }

    /// <summary>FNV-1a over each UTF-16 code unit, both bytes.</summary>
    internal static ulong Hash(ReadOnlySpan<char> line)
    {
        ulong hash = Offset;
        foreach (char c in line)
        {
            hash = (hash ^ (byte)c) * Prime;
            hash = (hash ^ (byte)(c >> 8)) * Prime;
        }

        return hash;
    }
}

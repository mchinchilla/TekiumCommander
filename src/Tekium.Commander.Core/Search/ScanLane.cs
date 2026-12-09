using System.Text;

namespace Tekium.Commander.Core.Search;

/// <summary>
/// One encoding's look at a file (docs/adr/0059): bytes decoded as they come, a character split between two reads
/// put back together, and the end of each read kept so a match across them is seen whole.
/// </summary>
internal sealed class ScanLane
{
    /// <summary>The most bytes decoded at once: bounds the window, whatever a read hands over.</summary>
    private const int Slice = 16 * 1024;

    private readonly ContentMatcher _matcher;
    private readonly Decoder _decoder;
    private readonly char[] _window;
    private int _kept;
    private bool _carried;

    public ScanLane(ContentMatcher matcher, Encoding encoding)
    {
        _matcher = matcher;
        _decoder = encoding.GetDecoder();
        _window = new char[matcher.Carry + encoding.GetMaxCharCount(Slice)];
    }

    public void Reset()
    {
        _decoder.Reset();
        _kept = 0;
        _carried = false;
    }

    /// <returns>Whether the text was found.</returns>
    public bool Push(ReadOnlySpan<byte> bytes, bool final)
    {
        do
        {
            ReadOnlySpan<byte> slice = bytes[..Math.Min(bytes.Length, Slice)];
            bytes = bytes[slice.Length..];
            bool last = final && bytes.IsEmpty;
            int decoded = _decoder.GetChars(slice, _window.AsSpan(_kept), flush: last);
            int length = _kept + decoded;
            if ((decoded > 0 || last) && _matcher.Matches(_window.AsSpan(0, length), _carried, last))
            {
                return true;
            }

            if (Keep(length))
            {
                return true;
            }
        }
        while (!bytes.IsEmpty);

        return false;
    }

    /// <summary>
    /// Moves what the next read needs to the front: the end of the text, or a regular expression's unfinished line.
    /// A line longer than what is kept is judged before its start is let go, so a minified file loses nothing; what
    /// is kept overlaps it, so a match across the cut is still seen whole.
    /// </summary>
    /// <returns>Whether the part let go holds the text.</returns>
    private bool Keep(int length)
    {
        int from;
        if (_matcher.IsRegex)
        {
            int line = _window.AsSpan(0, length).LastIndexOf('\n') + 1;
            from = Math.Max(line, length - _matcher.Carry);
            if (from > line && _matcher.MatchesLine(_window.AsSpan(line, length - line)))
            {
                return true;
            }
        }
        else
        {
            from = Math.Max(0, length - _matcher.Carry);
        }

        if (from > 0)
        {
            _window.AsSpan(from, length - from).CopyTo(_window);
            _carried = true;
        }

        _kept = length - from;
        return false;
    }
}

using System.Buffers;
using System.Text;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Core.Listing;

/// <summary>
/// Every name of a listing decoded once to UTF-16 into one pooled buffer: culture comparison, sort keys and filters work
/// on UTF-16 spans. ~2 ms and no steady-state allocation for 100 000 names.
/// </summary>
internal sealed class DecodedNames : IDisposable
{
    private char[] _chars;
    private int[] _offsets;
    private readonly int _count;

    public DecodedNames(DirectoryListing listing)
    {
        ArgumentNullException.ThrowIfNull(listing);
        _count = listing.Count;
        int capacity = 0;
        for (int i = 0; i < _count; i++)
        {
            capacity += listing.GetNameUtf8(i).Length; // UTF-16 never needs more units than UTF-8 bytes.
        }

        _chars = ArrayPool<char>.Shared.Rent(Math.Max(1, capacity));
        _offsets = ArrayPool<int>.Shared.Rent(_count + 1);
        int position = 0;
        for (int i = 0; i < _count; i++)
        {
            _offsets[i] = position;
            position += Encoding.UTF8.GetChars(listing.GetNameUtf8(i), _chars.AsSpan(position));
        }

        _offsets[_count] = position;
    }

    public ReadOnlySpan<char> this[int index] => _chars.AsSpan(_offsets[index], _offsets[index + 1] - _offsets[index]);

    /// <summary>Extension without the dot; empty for names without one and for dot-files like <c>.bashrc</c>.</summary>
    public ReadOnlySpan<char> ExtensionOf(int index)
    {
        ReadOnlySpan<char> name = this[index];
        int dot = name.LastIndexOf('.');
        return dot <= 0 ? [] : name[(dot + 1)..];
    }

    public void Dispose()
    {
        if (_chars.Length == 0)
        {
            return;
        }

        ArrayPool<char>.Shared.Return(_chars);
        ArrayPool<int>.Shared.Return(_offsets);
        _chars = [];
        _offsets = [];
    }
}

using Tekium.Commander.Abstractions;

namespace Tekium.Commander.Core.Listing;

/// <summary>Back/forward history of one panel, bounded like a browser's.</summary>
internal sealed class NavigationHistory(int capacity = 64)
{
    private readonly List<VfsPath> _entries = [];
    private int _current = -1;

    public bool CanGoBack => _current > 0;

    public bool CanGoForward => _current >= 0 && _current < _entries.Count - 1;

    /// <summary>Records a navigation. Revisiting the current path is not a step; visiting after going back drops forward.</summary>
    public void Visit(VfsPath path)
    {
        if (_current >= 0 && _entries[_current] == path)
        {
            return;
        }

        _entries.RemoveRange(_current + 1, _entries.Count - _current - 1);
        _entries.Add(path);
        if (_entries.Count > capacity)
        {
            _entries.RemoveAt(0);
        }

        _current = _entries.Count - 1;
    }

    public bool TryBack(out VfsPath path) => TryMove(-1, out path);

    public bool TryForward(out VfsPath path) => TryMove(1, out path);

    private bool TryMove(int step, out VfsPath path)
    {
        int target = _current + step;
        if (target < 0 || target >= _entries.Count)
        {
            path = default;
            return false;
        }

        _current = target;
        path = _entries[target];
        return true;
    }
}

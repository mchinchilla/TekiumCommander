using Tekium.Commander.Abstractions;
using Tekium.Commander.Operations.Search;

namespace Tekium.Commander.App.ViewModels;

/// <summary>
/// Gathers what a search finds on its threads (docs/adr/0059) until the window takes it: a few times a second, in
/// one batch, never one UI update per file found.
/// </summary>
internal sealed class SearchCollector : ISearchSink
{
    private readonly Lock _gate = new();
    private List<(VfsPath Path, bool IsDirectory)> _found = [];
    private List<(VfsPath Path, bool IsDirectory)> _spare = [];

    public void Found(VfsPath path, bool isDirectory)
    {
        lock (_gate)
        {
            _found.Add((path, isDirectory));
        }
    }

    /// <summary>What was found since the last call; the list handed back is reused on the next one.</summary>
    public List<(VfsPath Path, bool IsDirectory)> Take()
    {
        _spare.Clear();
        lock (_gate)
        {
            (_found, _spare) = (_spare, _found);
        }

        return _spare;
    }
}

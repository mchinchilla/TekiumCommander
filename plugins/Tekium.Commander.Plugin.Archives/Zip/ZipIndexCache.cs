using System.Diagnostics.CodeAnalysis;
using Tekium.Commander.Abstractions;

namespace Tekium.Commander.Plugin.Archives.Zip;

/// <summary>
/// The indexes of the last few archives opened, each valid only while its file's stamp is unchanged (docs/adr/0017).
/// Lives inside the provider, so unloading the plugin drops it; holds only paths and the plugin's own types.
/// </summary>
internal sealed class ZipIndexCache(int capacity)
{
    private readonly Lock _gate = new();
    private readonly List<(VfsPath File, ArchiveStamp Stamp, ZipIndex Index)> _entries = [];

    public bool TryGet(VfsPath file, ArchiveStamp stamp, [NotNullWhen(true)] out ZipIndex? index)
    {
        lock (_gate)
        {
            for (int i = 0; i < _entries.Count; i++)
            {
                if (_entries[i].File == file)
                {
                    if (_entries[i].Stamp == stamp)
                    {
                        index = _entries[i].Index;
                        return true;
                    }

                    _entries.RemoveAt(i);   // changed since: never served again
                    break;
                }
            }
        }

        index = null;
        return false;
    }

    public void Store(VfsPath file, ArchiveStamp stamp, ZipIndex index)
    {
        lock (_gate)
        {
            _entries.RemoveAll(entry => entry.File == file);
            _entries.Insert(0, (file, stamp, index));
            if (_entries.Count > capacity)
            {
                _entries.RemoveAt(_entries.Count - 1);
            }
        }
    }
}

namespace Tekium.Commander.Plugin.Archives.Gzip;

/// <summary>
/// Inflaters left where the last read of an archive stopped, by the index they were read for (a changed archive gets a
/// new index, so a stale inflater is never reused). Opening the next entry takes the one closest before it: copying a
/// whole archive, entry after entry in archive order, inflates it once (docs/adr/0042 §4). Holds no open file.
/// </summary>
internal sealed class InflaterCache : IAsyncDisposable
{
    /// <summary>Few: each holds a decompressor and its look-back, and few archives are read at once.</summary>
    private const int Capacity = 4;

    private readonly Lock _gate = new();
    private readonly List<(object Index, Inflater Inflater)> _idle = [];

    /// <summary>The idle inflater for <paramref name="index"/> that reaches <paramref name="offset"/>, furthest along; or null.</summary>
    public Inflater? Take(object index, long offset)
    {
        lock (_gate)
        {
            int best = -1;
            for (int i = 0; i < _idle.Count; i++)
            {
                (object owner, Inflater inflater) = _idle[i];
                if (ReferenceEquals(owner, index) && inflater.Reaches(offset) && (best < 0 || inflater.Position > _idle[best].Inflater.Position))
                {
                    best = i;
                }
            }

            if (best < 0)
            {
                return null;
            }

            Inflater taken = _idle[best].Inflater;
            _idle.RemoveAt(best);
            return taken;
        }
    }

    /// <summary>Keeps <paramref name="inflater"/> for the next read of <paramref name="index"/>; the oldest goes if full.</summary>
    /// <returns>The inflater to dispose, if one was let go.</returns>
    public Inflater? Keep(object index, Inflater inflater)
    {
        lock (_gate)
        {
            _idle.Add((index, inflater));
            if (_idle.Count <= Capacity)
            {
                return null;
            }

            Inflater oldest = _idle[0].Inflater;
            _idle.RemoveAt(0);
            return oldest;
        }
    }

    public async ValueTask DisposeAsync()
    {
        Inflater[] idle;
        lock (_gate)
        {
            idle = [.. _idle.Select(kept => kept.Inflater)];
            _idle.Clear();
        }

        foreach (Inflater inflater in idle)
        {
            await inflater.DisposeAsync().ConfigureAwait(false);
        }
    }
}

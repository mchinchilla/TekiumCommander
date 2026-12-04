namespace Tekium.Commander.Plugin.Archives.Compressed;

/// <summary>
/// Readers of an archive left where the last read stopped, by the index they were read for (a changed archive gets a
/// new index, so a stale reader is never reused). Opening the next entry takes the one that reaches it most cheaply:
/// copying a whole archive, entry after entry in archive order, decodes it once (docs/adr/0042 §4, 0043 §5). Holds no
/// open file: each reader reads through whichever handle the open that took it brings.
/// </summary>
/// <typeparam name="T">The reader kept.</typeparam>
internal sealed class IdleCache<T> : IAsyncDisposable
    where T : class, IAsyncDisposable
{
    /// <summary>Few: each holds a decompressor, maybe a thread, and few archives are read at once.</summary>
    private const int Capacity = 4;

    private readonly Lock _gate = new();
    private readonly List<(object Index, T Reader)> _idle = [];

    /// <summary>The idle reader for <paramref name="index"/> that <paramref name="rank"/> rates highest, or null.</summary>
    /// <param name="index">The index the reader was made for.</param>
    /// <param name="rank">How cheaply a reader gets there; negative when it cannot.</param>
    public T? Take(object index, Func<T, long> rank)
    {
        lock (_gate)
        {
            int best = -1;
            long bestRank = -1;
            for (int i = 0; i < _idle.Count; i++)
            {
                (object owner, T reader) = _idle[i];
                if (!ReferenceEquals(owner, index))
                {
                    continue;
                }

                long rated = rank(reader);
                if (rated >= 0 && rated > bestRank)
                {
                    best = i;
                    bestRank = rated;
                }
            }

            if (best < 0)
            {
                return null;
            }

            T taken = _idle[best].Reader;
            _idle.RemoveAt(best);
            return taken;
        }
    }

    /// <summary>Keeps <paramref name="reader"/> for the next read of <paramref name="index"/>; the oldest goes if full.</summary>
    /// <returns>The reader to dispose, if one was let go.</returns>
    public T? Keep(object index, T reader)
    {
        lock (_gate)
        {
            _idle.Add((index, reader));
            if (_idle.Count <= Capacity)
            {
                return null;
            }

            T oldest = _idle[0].Reader;
            _idle.RemoveAt(0);
            return oldest;
        }
    }

    /// <summary>Keeps <paramref name="reader"/>, disposing whichever reader that lets go.</summary>
    public async ValueTask KeepAsync(object index, T reader)
    {
        T? released = Keep(index, reader);
        if (released is not null)
        {
            await released.DisposeAsync().ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync()
    {
        T[] idle;
        lock (_gate)
        {
            idle = [.. _idle.Select(kept => kept.Reader)];
            _idle.Clear();
        }

        foreach (T reader in idle)
        {
            await reader.DisposeAsync().ConfigureAwait(false);
        }
    }
}

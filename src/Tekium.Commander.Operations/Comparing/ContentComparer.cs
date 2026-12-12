using System.Buffers;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Operations.Comparing;

/// <summary>
/// Compares two files byte for byte (docs/adr/0062), on any file systems, each through its own provider. Sizes first:
/// files of different sizes are different and nothing is read. Then both are read at once, a chunk from each, and
/// the chunks compared with a vectorized prefix search (one after the other when a single provider takes one call at a
/// time); the first byte that differs ends it. A read may return fewer
/// bytes than asked anywhere in a file (a remote or archive reader does), so each chunk is filled before comparing.
/// Two buffers for the whole comparison, nothing per chunk.
/// </summary>
internal static class ContentComparer
{
    /// <summary>Bytes read from each file before comparing: few round trips on a remote file, little memory.</summary>
    public const int ChunkSize = 1024 * 1024;

    /// <param name="leftProvider">Serves <paramref name="left"/>.</param>
    /// <param name="left">The first file; a link is followed.</param>
    /// <param name="rightProvider">Serves <paramref name="right"/>.</param>
    /// <param name="right">The second file; a link is followed.</param>
    /// <param name="progress">Told the size, then each chunk compared; null when nobody listens.</param>
    /// <param name="cancellationToken">Stops the comparison; the answer is then <see cref="ComparisonCancelled"/>.</param>
    public static async ValueTask<ContentComparison> CompareAsync(
        IFileSystemProvider leftProvider,
        VfsPath left,
        IFileSystemProvider rightProvider,
        VfsPath right,
        IComparisonProgress? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(leftProvider);
        ArgumentNullException.ThrowIfNull(rightProvider);
        (EntrySnapshot? leftFile, ContentComparison leftStop) = await FileAsync(leftProvider, left, cancellationToken).ConfigureAwait(false);
        if (leftFile is not { } leftEntry)
        {
            return leftStop;
        }

        (EntrySnapshot? rightFile, ContentComparison rightStop) = await FileAsync(rightProvider, right, cancellationToken).ConfigureAwait(false);
        if (rightFile is not { } rightEntry)
        {
            return rightStop;
        }

        if (leftEntry.Size != rightEntry.Size)
        {
            return new DifferentSize(leftEntry.Size, rightEntry.Size);
        }

        if (leftEntry.Path == rightEntry.Path && ReferenceEquals(leftProvider, rightProvider))
        {
            return new SameContent(leftEntry.Size);   // one file, reached twice: nothing to read
        }

        progress?.Sized(leftEntry.Size);

        (IReadHandle? leftHandle, ContentComparison leftNotOpened) = await OpenAsync(leftProvider, leftEntry.Path, left, cancellationToken).ConfigureAwait(false);
        if (leftHandle is null)
        {
            return leftNotOpened;
        }

        await using (leftHandle.ConfigureAwait(false))
        {
            (IReadHandle? rightHandle, ContentComparison rightNotOpened) = await OpenAsync(rightProvider, rightEntry.Path, right, cancellationToken).ConfigureAwait(false);
            if (rightHandle is null)
            {
                return rightNotOpened;
            }

            await using (rightHandle.ConfigureAwait(false))
            {
                byte[] leftBuffer = ArrayPool<byte>.Shared.Rent(ChunkSize);
                byte[] rightBuffer = ArrayPool<byte>.Shared.Rent(ChunkSize);
                try
                {
                    // One provider promising one call at a time (contract 0.7) reads one side, then the other.
                    bool overlap = !ReferenceEquals(leftProvider, rightProvider) || leftProvider.MaxConcurrentTransfers > 1;
                    return await ReadBothAsync(leftHandle, left, leftBuffer, rightHandle, right, rightBuffer, overlap, progress, cancellationToken).ConfigureAwait(false);
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(rightBuffer);
                    ArrayPool<byte>.Shared.Return(leftBuffer);
                }
            }
        }
    }

    private static async ValueTask<ContentComparison> ReadBothAsync(
        IReadHandle leftHandle,
        VfsPath left,
        byte[] leftBuffer,
        IReadHandle rightHandle,
        VfsPath right,
        byte[] rightBuffer,
        bool overlap,
        IComparisonProgress? progress,
        CancellationToken cancellationToken)
    {
        // Rented arrays can be longer than asked: both chunks are cut to the same length, or the files would drift apart.
        Memory<byte> leftChunk = leftBuffer.AsMemory(0, ChunkSize);
        Memory<byte> rightChunk = rightBuffer.AsMemory(0, ChunkSize);
        long offset = 0;
        while (true)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return new ComparisonCancelled();
            }

            // Where allowed, both reads in flight at once: a remote file and a local one each wait only for themselves.
            int leftCount, rightCount;
            ItemError? leftError, rightError;
            bool leftCancelled, rightCancelled;
            if (overlap)
            {
                ValueTask<(int Count, ItemError? Error, bool Cancelled)> leftFill = FillAsync(leftHandle, leftChunk, cancellationToken);
                ValueTask<(int Count, ItemError? Error, bool Cancelled)> rightFill = FillAsync(rightHandle, rightChunk, cancellationToken);
                (leftCount, leftError, leftCancelled) = await leftFill.ConfigureAwait(false);
                (rightCount, rightError, rightCancelled) = await rightFill.ConfigureAwait(false);
            }
            else
            {
                (leftCount, leftError, leftCancelled) = await FillAsync(leftHandle, leftChunk, cancellationToken).ConfigureAwait(false);
                (rightCount, rightError, rightCancelled) = await FillAsync(rightHandle, rightChunk, cancellationToken).ConfigureAwait(false);
            }

            if (leftCancelled || rightCancelled)
            {
                return new ComparisonCancelled();
            }

            if (leftError is { } leftFailure)
            {
                return new ComparisonFailed(left, leftFailure);
            }

            if (rightError is { } rightFailure)
            {
                return new ComparisonFailed(right, rightFailure);
            }

            int common = Math.Min(leftCount, rightCount);
            int same = leftBuffer.AsSpan(0, common).CommonPrefixLength(rightBuffer.AsSpan(0, common));
            if (same < common || leftCount != rightCount)
            {
                return new DifferentContent(offset + same);
            }

            if (common == 0)
            {
                return new SameContent(offset);
            }

            offset += common;
            progress?.Compared(common);
        }
    }

    /// <summary>Reads until <paramref name="chunk"/> is full or the file ends.</summary>
    /// <returns>The bytes read; or why reading stopped.</returns>
    private static async ValueTask<(int Count, ItemError? Error, bool Cancelled)> FillAsync(IReadHandle handle, Memory<byte> chunk, CancellationToken cancellationToken)
    {
        int filled = 0;
        while (filled < chunk.Length)
        {
            ReadResult read = await handle.ReadAsync(chunk[filled..], cancellationToken).ConfigureAwait(false);
            switch (read)
            {
                case BytesRead bytes when bytes.Count == 0:
                    return (filled, null, false);
                case BytesRead bytes:
                    filled += bytes.Count;
                    break;
                case Unreadable unreadable:
                    return (filled, unreadable, false);
                case Unavailable unavailable:
                    return (filled, unavailable, false);
                case Failed failed:
                    return (filled, failed, false);
                case Cancelled:
                    return (filled, null, true);
            }
        }

        return (filled, null, false);
    }

    /// <summary>The file at <paramref name="path"/>, a link followed to it; a link to a folder is not a file.</summary>
    /// <returns>Its snapshot, under the path it really has; or the answer when it is not a readable file.</returns>
    private static async ValueTask<(EntrySnapshot? File, ContentComparison Stop)> FileAsync(IFileSystemProvider provider, VfsPath path, CancellationToken cancellationToken)
    {
        (EntrySnapshot? entry, ContentComparison stop) = await StatAsync(provider, path, path, cancellationToken).ConfigureAwait(false);
        if (entry is not { Kind: FileEntryKind.SymbolicLink })
        {
            return (entry, stop);
        }

        if (provider is not IWritableFileSystemProvider resolving)
        {
            return (null, new ComparisonFailed(path, new NotAFile(path)));   // only a writable provider says where a link leads
        }

        ResolveResult resolved = await resolving.ResolveAsync(path, cancellationToken).ConfigureAwait(false);
        return resolved switch
        {
            Resolved target => await StatAsync(provider, target.Path, path, cancellationToken).ConfigureAwait(false),
            NotFound notFound => (null, new ComparisonFailed(path, notFound)),
            Denied denied => (null, new ComparisonFailed(path, denied)),
            Unavailable unavailable => (null, new ComparisonFailed(path, unavailable)),
            Failed failed => (null, new ComparisonFailed(path, failed)),
            Cancelled => (null, new ComparisonCancelled()),
        };
    }

    /// <summary>What is at <paramref name="path"/>, if it is a file; a link only where it was asked for.</summary>
    /// <param name="provider">Serves the path.</param>
    /// <param name="path">Where to look.</param>
    /// <param name="asked">The path the user gave, against which a failure is reported.</param>
    /// <param name="cancellationToken">Stops the call.</param>
    private static async ValueTask<(EntrySnapshot? File, ContentComparison Stop)> StatAsync(IFileSystemProvider provider, VfsPath path, VfsPath asked, CancellationToken cancellationToken)
    {
        StatResult stat = await provider.StatAsync(path, cancellationToken).ConfigureAwait(false);
        return stat switch
        {
            Found found when found.Entry.Kind == FileEntryKind.File || (found.Entry.Kind == FileEntryKind.SymbolicLink && path == asked) => (found.Entry, default),
            Found => (null, new ComparisonFailed(asked, new NotAFile(asked))),
            NotFound notFound => (null, new ComparisonFailed(asked, notFound)),
            Denied denied => (null, new ComparisonFailed(asked, denied)),
            Unreadable unreadable => (null, new ComparisonFailed(asked, unreadable)),
            Unavailable unavailable => (null, new ComparisonFailed(asked, unavailable)),
            Failed failed => (null, new ComparisonFailed(asked, failed)),
            Cancelled => (null, new ComparisonCancelled()),
        };
    }

    /// <summary>Opens the file for reading; the caller disposes the handle.</summary>
    /// <param name="provider">Serves the path.</param>
    /// <param name="path">The file, links already followed.</param>
    /// <param name="asked">The path the user gave, against which a failure is reported.</param>
    /// <param name="cancellationToken">Stops the call.</param>
    private static async ValueTask<(IReadHandle? Handle, ContentComparison Stop)> OpenAsync(IFileSystemProvider provider, VfsPath path, VfsPath asked, CancellationToken cancellationToken)
    {
        OpenReadResult open = await provider.OpenReadAsync(path, cancellationToken).ConfigureAwait(false);
        return open switch
        {
            Opened opened => (opened.Handle, default),
            NotFound notFound => (null, new ComparisonFailed(asked, notFound)),
            NotAFile notAFile => (null, new ComparisonFailed(asked, notAFile)),
            Denied denied => (null, new ComparisonFailed(asked, denied)),
            Locked locked => (null, new ComparisonFailed(asked, locked)),
            Unreadable unreadable => (null, new ComparisonFailed(asked, unreadable)),
            Unavailable unavailable => (null, new ComparisonFailed(asked, unavailable)),
            Failed failed => (null, new ComparisonFailed(asked, failed)),
            Cancelled => (null, new ComparisonCancelled()),
        };
    }
}

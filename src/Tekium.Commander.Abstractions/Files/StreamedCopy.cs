using System.Buffers;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Abstractions.Files;

/// <summary>
/// The reference file copy: read and write handles, one pooled buffer. Works between any two providers, so it is both
/// the default of <see cref="IWritableFileSystemProvider.CopyFileAsync"/> and the cross-provider path.
/// </summary>
public static class StreamedCopy
{
    /// <summary>Bytes per read. Large enough that per-call costs vanish against the copy itself.</summary>
    public const int BufferSize = 1024 * 1024;

    /// <summary>
    /// Copies <paramref name="source"/> into a new file at <paramref name="target"/>, then applies the source's
    /// metadata. Never replaces; on any failure or cancellation the partial target is deleted.
    /// </summary>
    /// <param name="from">Provider of the source.</param>
    /// <param name="source">File to copy.</param>
    /// <param name="to">Provider of the target.</param>
    /// <param name="target">New file. Its parent must exist.</param>
    /// <param name="progress">Receives bytes copied.</param>
    /// <param name="cancellationToken">Cancels the copy.</param>
    /// <returns>The outcome.</returns>
    public static async ValueTask<CopyFileResult> CopyAsync(
        IFileSystemProvider from,
        VfsPath source,
        IWritableFileSystemProvider to,
        VfsPath target,
        ICopyProgress progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        ArgumentNullException.ThrowIfNull(progress);

        StatResult stat = await from.StatAsync(source, cancellationToken).ConfigureAwait(false);
        (bool isFile, EntrySnapshot entry, CopyFileResult refused) = stat switch
        {
            Found found when found.Entry.Kind == FileEntryKind.File => (true, found.Entry, default(CopyFileResult)),
            Found => (false, default, new NotAFile(source)),
            NotFound notFound => (false, default, notFound),
            Denied denied => (false, default, denied),
            Unreadable unreadable => (false, default, unreadable),
            Unavailable unavailable => (false, default, unavailable),
            Failed failed => (false, default, failed),
            Cancelled cancelled => (false, default, cancelled),
        };
        if (!isFile)
        {
            return refused;
        }

        OpenReadResult open = await from.OpenReadAsync(source, cancellationToken).ConfigureAwait(false);
        (IReadHandle? reader, CopyFileResult notOpened) = open switch
        {
            Opened opened => (opened.Handle, default(CopyFileResult)),
            NotFound notFound => ((IReadHandle?)null, notFound),
            NotAFile notAFile => (null, notAFile),
            Denied denied => (null, denied),
            Locked locked => (null, locked),
            Unreadable unreadable => (null, unreadable),
            Unavailable unavailable => (null, unavailable),
            Failed failed => (null, failed),
            Cancelled cancelled => (null, cancelled),
        };
        if (reader is null)
        {
            return notOpened;
        }

        await using (reader.ConfigureAwait(false))
        {
            CreateFileResult created = await to.CreateFileAsync(target, cancellationToken).ConfigureAwait(false);
            (IWriteHandle? writer, CopyFileResult notCreated) = created switch
            {
                FileCreated file => (file.Handle, default(CopyFileResult)),
                AlreadyExists exists => ((IWriteHandle?)null, exists),
                NotFound notFound => (null, notFound),
                Denied denied => (null, denied),
                Locked locked => (null, locked),
                NoSpace noSpace => (null, noSpace),
                InvalidName invalid => (null, invalid),
                Unavailable unavailable => (null, unavailable),
                Failed failed => (null, failed),
                Cancelled cancelled => (null, cancelled),
            };
            if (writer is null)
            {
                return notCreated;
            }

            CopyFileResult outcome = await PumpAsync(reader, writer, entry, progress, cancellationToken).ConfigureAwait(false);
            if (outcome.Value is not Copied)
            {
                // Best effort, and not cancellable: the partial file must not survive the cancellation that caused it.
                await to.DeleteAsync(target, CancellationToken.None).ConfigureAwait(false);
            }

            return outcome;
        }
    }

    private static async ValueTask<CopyFileResult> PumpAsync(
        IReadHandle reader,
        IWriteHandle writer,
        EntrySnapshot entry,
        ICopyProgress progress,
        CancellationToken cancellationToken)
    {
        byte[] buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
        try
        {
            await using (writer.ConfigureAwait(false))
            {
                long total = 0;
                while (true)
                {
                    ReadResult read = await reader.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                    (int count, CopyFileResult readFailure) = read switch
                    {
                        BytesRead bytes => (bytes.Count, default(CopyFileResult)),
                        Unreadable unreadable => (-1, unreadable),
                        Unavailable unavailable => (-1, unavailable),
                        Failed failed => (-1, failed),
                        Cancelled cancelled => (-1, cancelled),
                    };
                    if (count < 0)
                    {
                        return readFailure;
                    }

                    if (count == 0)
                    {
                        break;
                    }

                    WriteResult written = await writer.WriteAsync(buffer.AsMemory(0, count), cancellationToken).ConfigureAwait(false);
                    (bool wrote, CopyFileResult writeFailure) = written switch
                    {
                        Written => (true, default(CopyFileResult)),
                        NoSpace noSpace => (false, noSpace),
                        Unavailable unavailable => (false, unavailable),
                        Failed failed => (false, failed),
                        Cancelled cancelled => (false, cancelled),
                    };
                    if (!wrote)
                    {
                        return writeFailure;
                    }

                    total += count;
                    progress.Advance(count);
                }

                CommitResult commit = await writer.CommitAsync(entry, cancellationToken).ConfigureAwait(false);
                return commit switch
                {
                    Committed => new Copied(total),
                    NoSpace noSpace => noSpace,
                    Unavailable unavailable => unavailable,
                    Failed failed => failed,
                    Cancelled cancelled => cancelled,
                };
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}

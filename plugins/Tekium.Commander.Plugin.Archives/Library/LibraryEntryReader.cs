using System.Diagnostics.CodeAnalysis;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Plugin.Archives.Blocking;
using Tekium.Commander.Plugin.Archives.Compressed;
using Tekium.Commander.Plugin.Archives.Zip;

namespace Tekium.Commander.Plugin.Archives.Library;

/// <summary>
/// Reads one 7z or RAR entry through a <see cref="LibrarySession"/> (docs/adr/0043 §5). Owns the archive handle for
/// this open only. Never reads past the entry's size, and at the end checks its CRC: the library does not always, and
/// a solid RAR read out of order gives wrong bytes without a word. A session that read an entry whole goes back to the
/// cache, positioned for the next.
/// </summary>
internal sealed class LibraryEntryReader(
    IRandomAccessReadHandle archive,
    VfsPath path,
    long size,
    LibraryEntryData data,
    IdleCache<LibrarySession> sessions,
    object index,
    Func<LibrarySession> newSession) : IReadHandle
{
    private LibrarySession? _session;
    private Stream? _content;
    private Crc32 _crc = new();
    private long _read;
    private bool _ended;
    private bool _finished;

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "The boundary with the compression library, which says damaged with any exception type (docs/adr/0043 §3).")]
    public async ValueTask<ReadResult> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return new Cancelled();
        }

        long left = size - _read;
        if (_ended || buffer.IsEmpty || left == 0)
        {
            return new BytesRead(0);
        }

        LibrarySession session = _session ??= sessions.Take(index, s => s.Rank(data.Ordinal)) ?? newSession();
        int count;
        try
        {
            Stream content = _content ??= await session.RunAsync(archive, () => session.Open(data.Ordinal), cancellationToken).ConfigureAwait(false);
            Memory<byte> wanted = buffer[..(int)Math.Min(buffer.Length, left)];
            count = await session.RunAsync(archive, () => content.Read(wanted.Span), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            return Fail(LibraryFailure.Of(exception, path, cancellationToken));
        }

        if (count == 0)
        {
            return Fail(new Unreadable(path, UnreadableReason.Damaged));   // the content ends before its size
        }

        _crc.Append(buffer.Span[..count]);
        _read += count;
        if (_read == size)
        {
            if (data.Crc != 0 && _crc.Value != data.Crc)
            {
                return Fail(new Unreadable(path, UnreadableReason.Damaged));
            }

            try
            {
                // The session may check the entry with the library's own means here (RAR's CRC or BLAKE2).
                await session.RunAsync(
                    archive,
                    () =>
                    {
                        session.Finished(data.Ordinal);
                        return 0;
                    },
                    cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                return Fail(LibraryFailure.Of(exception, path, cancellationToken));
            }

            _finished = true;
        }

        return new BytesRead(count);
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Letting go of a library stream that failed to close: the session is dropped instead of kept.")]
    public async ValueTask DisposeAsync()
    {
        if (_session is { } session)
        {
            _session = null;
            if (!session.Broken && _content is not null && !_finished)
            {
                try
                {
                    await session.RunAsync(
                        archive,
                        () =>
                        {
                            session.Abandon();
                            return 0;
                        },
                        CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception)
                {
                    session.Broken = true;
                }
            }

            if (session.Broken)
            {
                await session.DisposeAsync().ConfigureAwait(false);
            }
            else
            {
                await sessions.KeepAsync(index, session).ConfigureAwait(false);
            }
        }

        await archive.DisposeAsync().ConfigureAwait(false);
    }

    private ReadResult Fail(ReadResult result)
    {
        _ended = true;
        if (_session is not null)
        {
            _session.Broken = true;
        }

        return result;
    }
}

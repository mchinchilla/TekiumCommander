using System.Globalization;
using Renci.SshNet;
using Renci.SshNet.Sftp;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Plugin.Sftp.Sessions;

namespace Tekium.Commander.Plugin.Sftp.Files;

/// <summary>
/// A remote file being written under a temporary name next to its real one (see
/// <see cref="SftpFileSystem.CreateFileAsync"/>). Committing gives it the source's time and mode, closes it and
/// renames it into place; disposing without committing removes it.
/// </summary>
internal sealed class SftpWriteHandle(SftpSessions sessions, SftpClient client, SftpFileStream stream, VfsPath path, string part) : IWriteHandle
{
    private bool _closed;
    private bool _committed;

    /// <summary>A fixed-length name, so a name already at the server's limit still has room: hidden, and ours by name.</summary>
    public static string PartName() => string.Create(CultureInfo.InvariantCulture, $".tekium-{Guid.NewGuid():N}.part");

    public async ValueTask<WriteResult> WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken)
    {
        try
        {
            await stream.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
            return new Written();
        }
        catch (Exception exception) when (SftpFailure.IsExpected(exception, client))
        {
            SftpFailure failure = sessions.Classify(client, exception);
            return failure.Fault switch
            {
                SftpFault.Lost => new Unavailable(path, UnavailableReason.ConnectionLost),
                SftpFault.Cancelled => new Cancelled(),
                // SFTP v3 has no "no space": a full disk is a plain failure.
                SftpFault.NotFound or SftpFault.Denied or SftpFault.Failure => new Failed(path, failure.Code),
                _ => throw new ArgumentOutOfRangeException(nameof(buffer), failure.Fault, null),
            };
        }
    }

    /// <summary>
    /// SFTP v3 keeps times in whole seconds. The attributes are set by path, which follows a link: safe, the temporary
    /// file is ours. The rename never replaces: if the name was taken meanwhile, the commit fails and nothing is lost.
    /// </summary>
    public async ValueTask<CommitResult> CommitAsync(EntrySnapshot source, CancellationToken cancellationToken)
    {
        try
        {
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            SftpFileAttributes attributes = await client.GetAttributesAsync(part, cancellationToken).ConfigureAwait(false);
            attributes.LastWriteTimeUtc = new DateTime(source.LastWriteUtcTicks, DateTimeKind.Utc);
            if (source.UnixMode is { } mode)
            {
                SftpEntry.SetMode(attributes, mode);
            }

            await Task.Run(() => client.SetAttributes(part, attributes), cancellationToken).ConfigureAwait(false);
            _closed = true;
            await stream.DisposeAsync().ConfigureAwait(false);   // a close that fails is reported, not swallowed
            await client.RenameFileAsync(part, path.Path, cancellationToken).ConfigureAwait(false);
            _committed = true;
            return new Committed();
        }
        catch (Exception exception) when (SftpFailure.IsExpected(exception, client))
        {
            SftpFailure failure = sessions.Classify(client, exception);
            return failure.Fault switch
            {
                SftpFault.Lost => new Unavailable(path, UnavailableReason.ConnectionLost),
                SftpFault.Cancelled => new Cancelled(),
                SftpFault.NotFound or SftpFault.Denied or SftpFault.Failure => new Failed(path, failure.Code),
                _ => throw new ArgumentOutOfRangeException(nameof(source), failure.Fault, null),
            };
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (!_closed)
            {
                _closed = true;
                await stream.DisposeAsync().ConfigureAwait(false);
            }

            if (!_committed)
            {
                // Not cancellable: the temporary file must not outlive the failure or cancellation that ended the
                // write. On a lost connection this fails at once: the connection was dropped.
                await client.DeleteFileAsync(part, CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (Exception exception) when (SftpFailure.IsExpected(exception, client))
        {
            // Best effort after a failure that was already reported. A leftover is hidden, and named as ours.
            sessions.Classify(client, exception);
        }
    }
}

using Renci.SshNet;
using Renci.SshNet.Sftp;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Plugin.Sftp.Files;

/// <summary>A remote file just created, open for writing.</summary>
internal sealed class SftpWriteHandle(SftpClient client, SftpFileStream stream, VfsPath path) : IWriteHandle
{
    public async ValueTask<WriteResult> WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken)
    {
        try
        {
            await stream.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
            return new Written();
        }
        catch (Exception exception) when (SftpFailure.IsExpected(exception))
        {
            return Failure(SftpFailure.Of(exception));
        }
    }

    /// <summary>
    /// Flushes, then gives the file the source's time and mode. SFTP v3 keeps times in whole seconds. The attributes
    /// are set by path, which follows a link: safe here, the file was created exclusively and is still open.
    /// </summary>
    public async ValueTask<CommitResult> CommitAsync(EntrySnapshot source, CancellationToken cancellationToken)
    {
        try
        {
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            SftpFileAttributes attributes = await client.GetAttributesAsync(path.Path, cancellationToken).ConfigureAwait(false);
            attributes.LastWriteTimeUtc = new DateTime(source.LastWriteUtcTicks, DateTimeKind.Utc);
            if (source.UnixMode is { } mode)
            {
                SftpEntry.SetMode(attributes, mode);
            }

            await Task.Run(() => client.SetAttributes(path.Path, attributes), cancellationToken).ConfigureAwait(false);
            return new Committed();
        }
        catch (Exception exception) when (SftpFailure.IsExpected(exception))
        {
            SftpFailure failure = SftpFailure.Of(exception);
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
            await stream.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception exception) when (SftpFailure.IsExpected(exception))
        {
            // Only after a failure, which was already reported: a committed file was flushed before.
        }
    }

    private WriteResult Failure(SftpFailure failure) => failure.Fault switch
    {
        SftpFault.Lost => new Unavailable(path, UnavailableReason.ConnectionLost),
        SftpFault.Cancelled => new Cancelled(),
        // SFTP v3 has no "no space": a full disk is a plain failure.
        SftpFault.NotFound or SftpFault.Denied or SftpFault.Failure => new Failed(path, failure.Code),
        _ => throw new ArgumentOutOfRangeException(nameof(failure), failure.Fault, null),
    };
}

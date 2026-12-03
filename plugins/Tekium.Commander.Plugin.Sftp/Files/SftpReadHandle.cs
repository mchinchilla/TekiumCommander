using Renci.SshNet;
using Renci.SshNet.Sftp;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Plugin.Sftp.Sessions;

namespace Tekium.Commander.Plugin.Sftp.Files;

/// <summary>A remote file open for reading. Random access too, so an archive on a server opens like a local one.</summary>
internal sealed class SftpReadHandle(SftpSessions sessions, SessionLease lease, SftpFileStream stream, VfsPath path, long length) : IRandomAccessReadHandle
{
    private SftpClient Client => lease.Client;

    public long Length => length;

    public async ValueTask<ReadResult> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken)
    {
        try
        {
            return new BytesRead(await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false));
        }
        catch (Exception exception) when (SftpFailure.IsExpected(exception, Client))
        {
            return Failure(sessions.Classify(Client, exception));
        }
    }

    public ValueTask<ReadResult> ReadAtAsync(long offset, Memory<byte> buffer, CancellationToken cancellationToken)
    {
        stream.Position = offset;
        return ReadAsync(buffer, cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await stream.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception exception) when (SftpFailure.IsExpected(exception, Client))
        {
            // Closing a read handle on a dropped connection: nothing was lost, and there is no one to tell.
        }
        finally
        {
            lease.Dispose();
        }
    }

    private ReadResult Failure(SftpFailure failure) => failure.Fault switch
    {
        SftpFault.Lost => new Unavailable(path, UnavailableReason.ConnectionLost),
        SftpFault.Cancelled => new Cancelled(),
        SftpFault.NotFound or SftpFault.Denied or SftpFault.Failure => new Failed(path, failure.Code),
        _ => throw new ArgumentOutOfRangeException(nameof(failure), failure.Fault, null),
    };
}

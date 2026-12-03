using System.Globalization;
using System.IO.Pipelines;
using Renci.SshNet;
using Renci.SshNet.Sftp;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Plugin.Sftp.Sessions;

namespace Tekium.Commander.Plugin.Sftp.Files;

/// <summary>
/// A remote file being written under a temporary name next to its real one (see
/// <see cref="SftpFileSystem.CreateFileAsync"/>). The engine's blocks go through a pipe to SSH.NET's upload, which keeps
/// writes in flight (docs/adr/0023 §5): a write that returns <see cref="Written"/> was taken, not yet accepted by the
/// server, and a refusal comes back on a later write or on the commit. Committing ends the upload (which closes the
/// file), gives it the source's time and mode and renames it into place; disposing without committing removes it.
/// </summary>
internal sealed class SftpWriteHandle : IWriteHandle
{
    /// <summary>What the engine may run ahead of the network, on top of what is in flight.</summary>
    private static readonly PipeOptions Buffering = new(pauseWriterThreshold: 256 * 1024, resumeWriterThreshold: 128 * 1024, useSynchronizationContext: false);

    private readonly SftpSessions _sessions;
    private readonly SessionLease _lease;
    private readonly SftpClient _client;
    private readonly Pipe _pipe;
    private readonly UploadSource _source;
    private readonly Task _upload;
    private readonly VfsPath _path;
    private readonly string _part;
    private bool _finished;
    private bool _committed;

    private SftpWriteHandle(SftpSessions sessions, SessionLease lease, Pipe pipe, UploadSource source, Task upload, VfsPath path, string part)
    {
        _sessions = sessions;
        _lease = lease;
        _client = lease.Client;
        _pipe = pipe;
        _source = source;
        _upload = upload;
        _path = path;
        _part = part;
    }

    /// <summary>A fixed-length name, so a name already at the server's limit still has room: hidden, and ours by name.</summary>
    public static string PartName() => string.Create(CultureInfo.InvariantCulture, $".tekium-{Guid.NewGuid():N}.part");

    /// <summary>
    /// Creates <paramref name="part"/> (never replacing) and starts the upload into it. Returns once the file is open;
    /// a failure to open throws as SSH.NET reports it. Not cancellable once started: the handle ends it by finishing the
    /// file, so SSH.NET closes it on the server. The handle holds its own lease on the connection until disposed.
    /// </summary>
    public static async Task<SftpWriteHandle> OpenAsync(SftpSessions sessions, SessionLease lease, VfsPath path, string part)
    {
        SftpClient client = lease.Client;
        var pipe = new Pipe(Buffering);
#pragma warning disable CA2000 // Owned by the handle once open; disposed here otherwise.
        var source = new UploadSource(pipe.Reader, lease.Budget, () => client.GetAttributesAsync(part, CancellationToken.None));
#pragma warning restore CA2000
        Task upload = UploadAsync(client, pipe.Reader, source, part);
        await Task.WhenAny(source.Opened, upload).ConfigureAwait(false);
        if (upload.IsCompleted)
        {
            await source.DisposeAsync().ConfigureAwait(false);
            await upload.ConfigureAwait(false);   // the open failed: its exception
            throw new InvalidOperationException("The upload ended before the file was written.");
        }

        return new SftpWriteHandle(sessions, lease.Hold(), pipe, source, upload, path, part);
    }

    private static async Task UploadAsync(SftpClient client, PipeReader reader, UploadSource source, string part)
    {
        try
        {
            await client.UploadFileAsync(source, part, canOverride: false, source, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            // Ended either way: a writer waiting for room is told, and then awaits this task for why.
            await reader.CompleteAsync().ConfigureAwait(false);
        }
    }

    public async ValueTask<WriteResult> WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken)
    {
        try
        {
            FlushResult flushed = await _pipe.Writer.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (flushed.IsCompleted)
            {
                await _upload.ConfigureAwait(false);   // ended while data was still coming: only a failure ends it early
                throw new InvalidOperationException("The upload ended before its data.");
            }

            return new Written();
        }
        catch (Exception exception) when (SftpFailure.IsExpected(exception, _client))
        {
            SftpFailure failure = _sessions.Classify(_client, exception);
            return failure.Fault switch
            {
                SftpFault.Lost => new Unavailable(_path, UnavailableReason.ConnectionLost),
                SftpFault.Cancelled => new Cancelled(),
                // SFTP v3 has no "no space": a full disk is a plain failure.
                SftpFault.NotFound or SftpFault.Denied or SftpFault.Failure => new Failed(_path, failure.Code),
                _ => throw new ArgumentOutOfRangeException(nameof(buffer), failure.Fault, null),
            };
        }
    }

    /// <summary>
    /// SFTP v3 keeps times in whole seconds. The rename never replaces: if the name was taken meanwhile, a link to
    /// nothing included, the commit fails and nothing is lost.
    /// </summary>
    public async ValueTask<CommitResult> CommitAsync(EntrySnapshot source, CancellationToken cancellationToken)
    {
        try
        {
            await FinishAsync().ConfigureAwait(false);
            await _upload.WaitAsync(cancellationToken).ConfigureAwait(false);   // every write answered, and the file closed

            // By the entry, never by path (docs/adr/0023 §8): SSH.NET resolves every path it is given, so a rename to a
            // name taken by a link to nothing would land on the link's target. The entry's setstat and rename send the
            // part's own path and the target as given; a plain rename refuses any existing name, a link included.
            ISftpFile part = await _client.GetAsync(_part, cancellationToken).ConfigureAwait(false);
            part.LastWriteTimeUtc = new DateTime(source.LastWriteUtcTicks, DateTimeKind.Utc);
            if (source.UnixMode is { } mode)
            {
                SftpEntry.SetMode(part.Attributes, mode);
            }

            await Task.Run(part.UpdateStatus, cancellationToken).ConfigureAwait(false);
            await Task.Run(() => part.MoveTo(_path.Path), cancellationToken).ConfigureAwait(false);
            _committed = true;
            return new Committed();
        }
        catch (Exception exception) when (SftpFailure.IsExpected(exception, _client))
        {
            SftpFailure failure = _sessions.Classify(_client, exception);
            return failure.Fault switch
            {
                SftpFault.Lost => new Unavailable(_path, UnavailableReason.ConnectionLost),
                SftpFault.Cancelled => new Cancelled(),
                SftpFault.NotFound or SftpFault.Denied or SftpFault.Failure => new Failed(_path, failure.Code),
                _ => throw new ArgumentOutOfRangeException(nameof(source), failure.Fault, null),
            };
        }
    }

    public async ValueTask DisposeAsync()
    {
        await FinishAsync().ConfigureAwait(false);
        bool refused = false;
        try
        {
            await _upload.ConfigureAwait(false);
        }
        catch (Exception exception) when (SftpFailure.IsExpected(exception, _client))
        {
            // Already reported by the write or commit that met it.
            refused = _sessions.Classify(_client, exception).Fault is SftpFault.NotFound or SftpFault.Denied or SftpFault.Failure;
        }

        await _source.DisposeAsync().ConfigureAwait(false);   // gives its share of the budget back
        if (_committed)
        {
            _lease.Dispose();
            return;
        }

        try
        {
            // Not cancellable: the temporary file must not outlive the failure or cancellation that ended the write. On
            // a lost connection this fails at once: the connection was dropped.
            await _client.DeleteFileAsync(_part, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception) when (SftpFailure.IsExpected(exception, _client))
        {
            // Best effort after a failure that was already reported. A leftover is hidden, and named as ours.
            _sessions.Classify(_client, exception);
        }

        if (!refused)
        {
            _lease.Dispose();
            return;
        }

        // SSH.NET's upload ends at a refused write without closing the file, and offers no way to close it: on a full
        // disk, the deleted file would keep its space until the connection ends. Retired, it closes once the files in
        // flight beside this one end (docs/adr/0024 §5); this lease is released first, or it would wait for itself.
        Task retired = _sessions.RetireAsync(_client);
        _lease.Dispose();
        await retired.ConfigureAwait(false);
    }

    /// <summary>The end of the file: SSH.NET sends what remains, waits for every answer and closes the file.</summary>
    private async ValueTask FinishAsync()
    {
        if (!_finished)
        {
            _finished = true;
            await _pipe.Writer.CompleteAsync().ConfigureAwait(false);
        }
    }
}

using System.Buffers;
using System.IO.Pipelines;
using Renci.SshNet;

namespace Tekium.Commander.Plugin.Sftp.Files;

/// <summary>
/// What SSH.NET's upload reads: the engine's blocks, through a pipe, with at most <see cref="MaxInFlight"/> bytes
/// sent and not yet acknowledged (docs/adr/0023 §5). SSH.NET's upload sends a write per read without waiting for its
/// answer; this bound keeps a slow link from holding megabytes behind a single timeout, and a slow engine from mattering.
/// </summary>
internal sealed class UploadSource(PipeReader reader, Func<Task> barrier) : Stream, IProgress<UploadFileProgressReport>
{
    /// <summary>
    /// 32 writes of 32 KB: 20 MB/s at a 50 ms round trip, and a link down to ~35 KB/s still drains it within the
    /// 30-second operation timeout. OpenSSH's sftp keeps 64.
    /// </summary>
    public const long MaxInFlight = 1 << 20;

    /// <summary>How long acknowledgements may pause before the barrier asks the server where it is.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(1);

    private readonly TaskCompletionSource _opened = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly SemaphoreSlim _acknowledged = new(0);
    private long _sent;
    private long _acked;

    /// <summary>Completes when SSH.NET first reads: it reads only once the remote file is open.</summary>
    public Task Opened => _opened.Task;

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    /// <summary>Called by SSH.NET, on its receive thread, for each write the server accepted, in order.</summary>
    public void Report(UploadFileProgressReport value)
    {
        Volatile.Write(ref _acked, (long)value.TotalBytesUploaded);
        _acknowledged.Release();
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        _opened.TrySetResult();
        ReadResult read = await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        ReadOnlySequence<byte> data = read.Buffer;
        if (data.IsEmpty)
        {
            // The writer finished: the end of the file. Nothing more to bound; SSH.NET waits for what is in flight.
            reader.AdvanceTo(data.End);
            return 0;
        }

        await RoomAsync().ConfigureAwait(false);
        int count = (int)Math.Min(buffer.Length, data.Length);
        data.Slice(0, count).CopyTo(buffer.Span);
        reader.AdvanceTo(data.GetPosition(count));
        _sent += count;
        return count;
    }

    /// <summary>
    /// Waits until the server has acknowledged enough. A failed write is never acknowledged, and SSH.NET reports it only
    /// on its next read: if acknowledgements pause, a request answered after every write in flight (the server answers in
    /// order) says whether they were answered. Answered and still unacknowledged: one failed, and returning lets SSH.NET
    /// throw it before it sends anything more. Not answered within the operation timeout: the server stopped, and the
    /// barrier throws SSH.NET's timeout, which ends the upload as a lost connection.
    /// </summary>
    private async Task RoomAsync()
    {
        while (_sent - Volatile.Read(ref _acked) >= MaxInFlight)
        {
            if (await _acknowledged.WaitAsync(Patience).ConfigureAwait(false))
            {
                continue;
            }

            await barrier().ConfigureAwait(false);
            if (_sent - Volatile.Read(ref _acked) >= MaxInFlight)
            {
                return;
            }
        }
    }

    public override int Read(byte[] buffer, int offset, int count) =>
        throw new NotSupportedException("SSH.NET's asynchronous upload reads asynchronously.");

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _acknowledged.Dispose();
        }

        base.Dispose(disposing);
    }
}

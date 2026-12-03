using System.Buffers;
using System.IO.Pipelines;
using Renci.SshNet;
using Tekium.Commander.Plugin.Sftp.Sessions;

namespace Tekium.Commander.Plugin.Sftp.Files;

/// <summary>
/// What SSH.NET's upload reads: the engine's blocks, through a pipe, with what is sent and not yet acknowledged taken
/// from the connection's <see cref="UploadBudget"/> (docs/adr/0023 §5, docs/adr/0024 §6). SSH.NET's upload sends a
/// write per read without waiting for its answer; the budget keeps a slow link from holding megabytes behind a single
/// timeout, however many upload at once, and a slow engine from mattering.
/// </summary>
internal sealed class UploadSource(PipeReader reader, UploadBudget budget, Func<Task> barrier) : Stream, IProgress<UploadFileProgressReport>
{
    /// <summary>
    /// A connection's budget: 32 writes of 32 KB, 20 MB/s at a 50 ms round trip, and a link down to ~35 KB/s still
    /// drains it within the 30-second operation timeout. OpenSSH's sftp keeps 64; kept at 1 MB by decision (docs/adr/0023 §5).
    /// </summary>
    public const long MaxInFlight = 1 << 20;

    /// <summary>How long acknowledgements may pause before the barrier asks the server where it is.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(1);

    private readonly TaskCompletionSource _opened = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private long _sent;
    private int _disposed;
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
        long acked = (long)value.TotalBytesUploaded;
        if (Volatile.Read(ref _disposed) == 0)
        {
            budget.Return(acked - Interlocked.Exchange(ref _acked, acked));   // late reports: given back on dispose
        }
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

        int count = (int)Math.Min(buffer.Length, data.Length);
        await RoomAsync(count).ConfigureAwait(false);
        data.Slice(0, count).CopyTo(buffer.Span);
        reader.AdvanceTo(data.GetPosition(count));
        return count;
    }

    /// <summary>Waits for room in the budget.</summary>
    /// <remarks>
    /// Takes <paramref name="count"/> bytes from the budget, waiting until the server has acknowledged enough. A failed
    /// write is never acknowledged, and SSH.NET reports it only on its next read: if acknowledgements pause while this
    /// upload has writes out, a request answered after all of them (the server answers in order) says whether they were
    /// answered. Answered and still unacknowledged: one failed, and returning lets SSH.NET throw it before it sends
    /// anything more. Not answered within the operation timeout: the server stopped, and the barrier throws SSH.NET's
    /// timeout, which ends the upload as a lost connection. With nothing of its own out, it waits: the uploads holding
    /// the budget are bounded by their own barriers, and give their share back when they end.
    /// </remarks>
    private async Task RoomAsync(int count)
    {
        while (true)
        {
            Task changed = budget.Changed;
            if (budget.TryTake(count))
            {
                break;
            }

            if (await ReturnedWithinPatienceAsync(changed).ConfigureAwait(false) || Outstanding == 0)
            {
                continue;
            }

            await barrier().ConfigureAwait(false);
            if (Outstanding > 0)
            {
                budget.Take(count);   // SSH.NET throws the refusal before sending it; disposing gives it back
                break;
            }
        }

        _sent += count;
    }

    /// <summary>Whether some upload gave budget back before <see cref="Patience"/> ran out.</summary>
    private static async Task<bool> ReturnedWithinPatienceAsync(Task changed)
    {
        using var timer = new CancellationTokenSource();
        Task first = await Task.WhenAny(changed, Task.Delay(Patience, timer.Token)).ConfigureAwait(false);
        await timer.CancelAsync().ConfigureAwait(false);
        return first == changed;
    }

    /// <summary>Sent by this upload and not yet acknowledged.</summary>
    private long Outstanding => _sent - Volatile.Read(ref _acked);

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
        if (disposing && Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            // Ended either way: what it still had out is not this upload's any more. A refused write is never
            // acknowledged, so without this its share would be lost to the connection for good.
            budget.Return(_sent - Interlocked.Exchange(ref _acked, _sent));
        }

        base.Dispose(disposing);
    }
}

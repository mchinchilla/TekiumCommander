using Xunit;

namespace Tekium.Commander.Operations.Tests;

public sealed class QueueTests : IDisposable
{
    private readonly MemoryFileSystem _fs = new();
    private readonly Engine _engine;
    private readonly OperationQueue _queue;

    public QueueTests()
    {
        _engine = new Engine(_fs);
        _queue = new OperationQueue(_engine.Catalog, TimeProvider.System);
        _fs.AddDirectory("/src");
        _fs.AddDirectory("/dst");
        _fs.AddFile("/src/a.txt", "a");
    }

    [Fact]
    public async Task EnqueueNeverRunsTheIoInline()
    {
        // Every provider call completes synchronously, so only an explicit hop keeps a copy off the UI thread. The
        // first call waits for the caller: run inline, the caller would still be inside Enqueue and the wait would
        // time out. (Comparing thread ids proves nothing here: the pool may reuse the caller's thread once it awaits.)
        using var release = new ManualResetEventSlim();
        int calls = 0;
        bool timedOut = false;
        _fs.BeforeCall = _ =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                timedOut = !release.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            }
        };

        QueuedOperation copy = _queue.Enqueue(new CopyRequest([_fs.Path("/src/a.txt")], _fs.Path("/dst")), _engine.Observer);

        Assert.False(copy.Completion.IsCompleted);
        release.Set();
        await copy.Completion;
        Assert.False(timedOut);
        Assert.Equal("a", _fs.Content("/dst/a.txt"));
    }

    [Fact]
    public async Task CancelAllStopsTheRunningOperationAndTheWaitingOnes()
    {
        // Closing the window while busy (docs/adr/0014): nothing may keep running, and nothing waiting may start.
        using var release = new ManualResetEventSlim();
        int calls = 0;
        _fs.BeforeCall = _ =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                release.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            }
        };
        _fs.AddFile("/src/b.txt", "b");

        QueuedOperation running = _queue.Enqueue(new CopyRequest([_fs.Path("/src/a.txt")], _fs.Path("/dst")), _engine.Observer);
        QueuedOperation waiting = _queue.Enqueue(new DeleteRequest([_fs.Path("/src/b.txt")], Permanent: true), _engine.Observer);

        Assert.True(_queue.IsBusy);
        _queue.CancelAll();
        release.Set();
        OperationReport first = await running.Completion;
        OperationReport second = await waiting.Completion;

        Assert.Equal(OperationEnd.Cancelled, first.End);
        Assert.Equal(OperationEnd.Cancelled, second.End);
        Assert.True(_fs.Exists("/src/b.txt"));
        Assert.False(_queue.IsBusy);
    }

    [Fact]
    public async Task OperationsRunOneAfterAnotherInOrder()
    {
        QueuedOperation copy = _queue.Enqueue(new CopyRequest([_fs.Path("/src/a.txt")], _fs.Path("/dst")), _engine.Observer);
        QueuedOperation delete = _queue.Enqueue(new DeleteRequest([_fs.Path("/src/a.txt")], Permanent: true), _engine.Observer);

        await Task.WhenAll(copy.Completion, delete.Completion);

        Assert.Equal("a", _fs.Content("/dst/a.txt"));
        Assert.False(_fs.Exists("/src/a.txt"));
    }

    [Fact]
    public async Task UndoLastReversesTheNewestOperation()
    {
        await _queue.Enqueue(new CreateDirectoryRequest(_fs.Path("/first")), _engine.Observer).Completion;
        await _queue.Enqueue(new CopyRequest([_fs.Path("/src/a.txt")], _fs.Path("/dst")), _engine.Observer).Completion;

        await _queue.UndoLast(_engine.Observer)!.Completion;

        Assert.False(_fs.Exists("/dst/a.txt"));
        Assert.True(_fs.Exists("/first"));
        Assert.True(_queue.CanUndo);

        await _queue.UndoLast(_engine.Observer)!.Completion;

        Assert.False(_fs.Exists("/first"));
        Assert.False(_queue.CanUndo);
        Assert.Null(_queue.UndoLast(_engine.Observer));
    }

    [Fact]
    public async Task AnOperationCancelledWhileWaitingNeverTouchesAnything()
    {
        var gate = new TaskCompletionSource();
        _engine.Observer.Answer(Core.Transfers.ConflictAction.Skip);
        _fs.AddFile("/dst/a.txt", "held");
        _fs.BeforeCall = call =>
        {
            if (call == "stat /dst/a.txt")
            {
                gate.Task.Wait();
            }
        };
        QueuedOperation first = _queue.Enqueue(new CopyRequest([_fs.Path("/src/a.txt")], _fs.Path("/dst")), _engine.Observer);
        QueuedOperation second = _queue.Enqueue(new DeleteRequest([_fs.Path("/src/a.txt")], Permanent: true), _engine.Observer);

        second.Cancel();
        _fs.BeforeCall = null;
        gate.SetResult();
        await first.Completion;
        OperationReport report = await second.Completion;

        Assert.Equal(OperationEnd.Cancelled, report.End);
        Assert.True(_fs.Exists("/src/a.txt"));
    }

    public void Dispose() => _queue.Dispose();
}

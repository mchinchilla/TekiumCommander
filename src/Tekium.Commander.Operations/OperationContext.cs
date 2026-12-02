using System.Diagnostics.CodeAnalysis;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Core.Modules;
using Tekium.Commander.Core.Transfers;

namespace Tekium.Commander.Operations;

/// <summary>
/// State of one running operation: providers, conflict policy, counters, the report and its journal. Progress goes to
/// the observer at most every <see cref="ProgressInterval"/>. One operation at a time uses it: not thread-safe.
/// The first entry failing as <see cref="Unavailable"/> stops the operation (<see cref="OperationEnd.Interrupted"/>):
/// its token is cancelled, so the walk unwinds instead of failing every remaining entry against a server that is gone.
/// </summary>
internal sealed class OperationContext(ModuleCatalog catalog, IOperationObserver observer, TimeProvider time, CancellationToken cancellationToken)
    : ICopyProgress, IDisposable
{
    public static readonly TimeSpan ProgressInterval = TimeSpan.FromMilliseconds(100);

    private readonly ConflictPolicy _policy = new();
    private int _filesDone;
    private int _filesTotal;
    private long _bytesDone;
    private long _bytesTotal;
    private VfsPath _current;
    private bool _scanning;
    private long _lastReport = long.MinValue;
    private bool _interrupted;
    private readonly CancellationTokenSource _stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

    /// <summary>The caller's cancellation, or this operation stopping on an unreachable file system.</summary>
    public CancellationToken Token => _stop.Token;

    public OperationReport Report { get; } = new();

    public UndoJournal Journal => Report.Journal;

    public bool TryProvider(VfsPath path, [NotNullWhen(true)] out IFileSystemProvider? provider) =>
        catalog.TryGetFileSystem(path.Scheme, out provider);

    // ---- counting ----

    public void BeginScan() => _scanning = true;

    public void Found(int files, long bytes)
    {
        _filesTotal += files;
        _bytesTotal += bytes;
        Tick(force: false);
    }

    public void EndScan()
    {
        _scanning = false;
        Tick(force: true);
    }

    public void Begin(VfsPath current)
    {
        _current = current;
        Tick(force: false);
    }

    public void Advance(long bytes)
    {
        _bytesDone += bytes;
        Tick(force: false);
    }

    /// <summary>A file (or a folder, as one entry) was handled.</summary>
    public void Done()
    {
        Report.Done++;
        _filesDone++;
        Tick(force: false);
    }

    public void Skip(VfsPath path, SkipReason reason)
    {
        Report.Skipped.Add(new ItemSkipped(path, reason));
        _filesDone++;
    }

    public void Fail(VfsPath path, ItemError error)
    {
        Report.Failed.Add(new ItemFailed(path, error));
        _filesDone++;
        if (error.Value is Unavailable && !_interrupted)
        {
            _interrupted = true;
            _stop.Cancel();
        }
    }

    /// <summary>Final progress: whatever the walk could not count (a folder moved by one rename) is done now.</summary>
    public void Finish(OperationEnd end)
    {
        Report.End = _interrupted ? OperationEnd.Interrupted : end;
        if (end == OperationEnd.Completed)
        {
            _filesDone = Math.Max(_filesDone, _filesTotal);
            _bytesDone = Math.Max(_bytesDone, _bytesTotal);
        }

        Tick(force: true);
    }

    // ---- conflicts ----

    /// <summary>Decides a conflict from the policy, asking the user when no standing answer covers it.</summary>
    public async ValueTask<ConflictDecision> DecideAsync(EntrySnapshot existing, EntrySnapshot incoming)
    {
        ConflictDecision decision = _policy.Decide(existing, incoming);
        if (decision.Value is not AskUser)
        {
            return decision;
        }

        ConflictAnswer answer = await observer.ConflictAsync(existing, incoming, Token).ConfigureAwait(false);
        return _policy.Answer(answer, existing, incoming);
    }

    public void Dispose() => _stop.Dispose();

    private void Tick(bool force)
    {
        long now = time.GetTimestamp();
        if (!force && _lastReport != long.MinValue && time.GetElapsedTime(_lastReport, now) < ProgressInterval)
        {
            return;
        }

        _lastReport = now;
        observer.Progress(new OperationProgress(_filesDone, _filesTotal, _bytesDone, _bytesTotal, _current, _scanning));
    }
}

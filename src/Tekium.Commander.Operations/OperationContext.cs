using System.Diagnostics.CodeAnalysis;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Core.Modules;
using Tekium.Commander.Core.Transfers;

namespace Tekium.Commander.Operations;

/// <summary>
/// State of one running operation: providers, conflict policy, counters, the report and its journal. Progress goes to
/// the observer at most every <see cref="ProgressInterval"/>. Safe for the files of one operation running at once
/// (docs/adr/0024): counters, report, journal and progress change under one lock, and conflicts are decided one at a
/// time. The first entry failing as <see cref="Unavailable"/> stops the operation (<see cref="OperationEnd.Interrupted"/>):
/// its token is cancelled, so the walk unwinds instead of failing every remaining entry against a server that is gone;
/// files in flight that meet the same outage are not reported again.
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
    private long _currentDone;
    private long _currentTotal;
    private bool _scanning;
    private readonly long _started = time.GetTimestamp();

    /// <summary>Time spent waiting for the user's answer to a conflict: left out of <see cref="OperationProgress.Elapsed"/>.</summary>
    private TimeSpan _answering;
    private long _lastReport = long.MinValue;
    private bool _interrupted;
    private readonly CancellationTokenSource _stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
    private readonly Lock _lock = new();

    /// <summary>One question at a time; a standing answer given meanwhile covers the ones waiting.</summary>
    private readonly SemaphoreSlim _asking = new(1, 1);

    /// <summary>The caller's cancellation, or this operation stopping on an unreachable file system.</summary>
    public CancellationToken Token => _stop.Token;

    public OperationReport Report { get; } = new();

    /// <summary>Now, as UTC ticks: what a new archive is stamped with.</summary>
    public long UtcNowTicks => time.GetUtcNow().UtcTicks;

    public UndoJournal Journal => Report.Journal;

    public bool TryProvider(VfsPath path, [NotNullWhen(true)] out IFileSystemProvider? provider) =>
        catalog.TryGetFileSystem(path.Scheme, out provider);

    // ---- counting ----

    public void BeginScan()
    {
        lock (_lock)
        {
            _scanning = true;
        }
    }

    public void Found(int files, long bytes)
    {
        lock (_lock)
        {
            _filesTotal += files;
            _bytesTotal += bytes;
            Tick(force: false);
        }
    }

    public void EndScan()
    {
        lock (_lock)
        {
            _scanning = false;
            Tick(force: true);
        }
    }

    /// <summary>An entry starts. With several files at once, the progress shows the last one that started.</summary>
    /// <param name="current">The entry.</param>
    /// <param name="size">
    /// A file's size, for its own progress, only when it is the one file in flight: every byte advanced until the next
    /// entry begins is its. 0 for anything else.
    /// </param>
    public void Begin(VfsPath current, long size = 0)
    {
        lock (_lock)
        {
            _current = current;
            _currentDone = 0;
            _currentTotal = size;
            Tick(force: false);
        }
    }

    public void Advance(long bytes)
    {
        lock (_lock)
        {
            _bytesDone += bytes;
            if (_currentTotal > 0)
            {
                _currentDone += bytes;
            }

            Tick(force: false);
        }
    }

    /// <summary>A file (or a folder, as one entry) was handled.</summary>
    public void Done()
    {
        lock (_lock)
        {
            Report.Done++;
            _filesDone++;
            Tick(force: false);
        }
    }

    /// <summary>
    /// One of the operation's own sources, as the caller gave it, is done, everything under it included: the panel it
    /// was marked in unmarks it now, not when the whole operation ends.
    /// </summary>
    public void SourceDone(VfsPath source) => observer.SourceDone(source);

    public void Skip(VfsPath path, SkipReason reason)
    {
        lock (_lock)
        {
            Report.Skipped.Add(new ItemSkipped(path, reason));
            _filesDone++;
        }
    }

    public void Fail(VfsPath path, ItemError error)
    {
        bool interrupting = false;
        lock (_lock)
        {
            if (error.Value is Unavailable)
            {
                if (_interrupted)
                {
                    return;   // the same outage, met by another file in flight: reported once
                }

                _interrupted = interrupting = true;
            }

            Report.Failed.Add(new ItemFailed(path, error));
            _filesDone++;
        }

        if (interrupting)
        {
            Stop();
        }
    }

    /// <summary>
    /// Stops the operation: nothing more starts, and what is in flight sees its token cancelled. Outside the lock: the
    /// token's callbacks run here, and one waiting on another thread that needs the lock would never return.
    /// </summary>
    public void Stop() => _stop.Cancel();

    /// <summary>A change undo can reverse, in the order the dependencies need (docs/adr/0024 §3).</summary>
    public void Record(UndoStep step)
    {
        lock (_lock)
        {
            Report.Journal.Steps.Add(step);
        }
    }

    /// <summary>A change undo cannot reverse, to tell the user.</summary>
    public void RecordLost(NotUndoable lost)
    {
        lock (_lock)
        {
            Report.Journal.Lost.Add(lost);
        }
    }

    /// <summary>Final progress: whatever the walk could not count (a folder moved by one rename) is done now.</summary>
    public void Finish(OperationEnd end)
    {
        lock (_lock)
        {
            Report.End = _interrupted ? OperationEnd.Interrupted : end;
            if (end == OperationEnd.Completed)
            {
                _filesDone = Math.Max(_filesDone, _filesTotal);
                _bytesDone = Math.Max(_bytesDone, _bytesTotal);
            }

            Tick(force: true);
        }
    }

    // ---- conflicts ----

    /// <summary>Decides a conflict from the policy, asking the user when no standing answer covers it.</summary>
    /// <remarks>
    /// One at a time, in the order the files arrive (docs/adr/0024 §4). The policy is read once the turn comes, so an
    /// answer "for all" given meanwhile covers this one without asking. Not cancellable while waiting for the turn:
    /// the question being asked ends when the operation stops, and then this one is a stop too.
    /// </remarks>
    public async ValueTask<ConflictDecision> DecideAsync(EntrySnapshot existing, EntrySnapshot incoming)
    {
        await _asking.WaitAsync().ConfigureAwait(false);
        try
        {
            if (Token.IsCancellationRequested)
            {
                return new CancelOperation();
            }

            ConflictDecision decision = _policy.Decide(existing, incoming);
            if (decision.Value is not AskUser)
            {
                return decision;
            }

            long asked = time.GetTimestamp();
            ConflictAnswer answer;
            try
            {
                answer = await observer.ConflictAsync(existing, incoming, Token).ConfigureAwait(false);
            }
            finally
            {
                lock (_lock)
                {
                    _answering += time.GetElapsedTime(asked);
                }
            }

            return _policy.Answer(answer, existing, incoming);
        }
        finally
        {
            _asking.Release();
        }
    }

    public void Dispose()
    {
        _stop.Dispose();
        _asking.Dispose();
    }

    /// <summary>Under the lock: the observer hears one report at a time.</summary>
    private void Tick(bool force)
    {
        long now = time.GetTimestamp();
        if (!force && _lastReport != long.MinValue && time.GetElapsedTime(_lastReport, now) < ProgressInterval)
        {
            return;
        }

        _lastReport = now;
        observer.Progress(new OperationProgress(
            _filesDone, _filesTotal, _bytesDone, _bytesTotal, _current, _scanning, _currentDone, _currentTotal, time.GetElapsedTime(_started, now) - _answering));
    }
}

using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Core.Transfers;

namespace Tekium.Commander.Operations.Tests;

/// <summary>Answers conflicts from a script and records what the engine reported.</summary>
internal sealed class ScriptedObserver : IOperationObserver
{
    private readonly Queue<ConflictAnswer> _answers = new();

    /// <summary>Conflicts the engine asked about, as (existing, incoming) paths.</summary>
    public List<(string Existing, string Incoming)> Asked { get; } = [];

    public List<OperationProgress> Reports { get; } = [];

    /// <summary>The sources the engine said were done, in the order it said so.</summary>
    public List<string> SourcesDone { get; } = [];

    public void SourceDone(VfsPath source)
    {
        lock (_lock)
        {
            SourcesDone.Add(source.Path);
        }
    }

    /// <summary>Runs on each progress report: to cancel mid-operation.</summary>
    public Action<OperationProgress>? OnProgress { get; set; }

    public ScriptedObserver Answer(ConflictAction action, bool forAll = false)
    {
        _answers.Enqueue(new ConflictAnswer(action, forAll));
        return this;
    }

    public void Progress(in OperationProgress progress)
    {
        Reports.Add(progress);
        OnProgress?.Invoke(progress);
    }

    /// <summary>The most questions open at once: the engine asks one at a time (docs/adr/0024 §4).</summary>
    public int PeakAsking => Volatile.Read(ref _peakAsking);

    private readonly Lock _lock = new();
    private int _asking;
    private int _peakAsking;

    /// <summary>Runs as each question is asked: to let time pass while the user thinks.</summary>
    public Action? OnAsk { get; set; }

    /// <summary>Yields while the question is open, so a second one asked meanwhile would overlap and be counted.</summary>
    public async ValueTask<ConflictAnswer> ConflictAsync(EntrySnapshot existing, EntrySnapshot incoming, CancellationToken cancellationToken)
    {
        int asking = Interlocked.Increment(ref _asking);
        lock (_lock)
        {
            _peakAsking = Math.Max(_peakAsking, asking);
            Asked.Add((existing.Path.Path, incoming.Path.Path));
        }

        OnAsk?.Invoke();

        try
        {
            await Task.Yield();
            lock (_lock)
            {
                return _answers.Count == 0
                    ? throw new InvalidOperationException($"Unexpected conflict: {existing.Path.Path} <- {incoming.Path.Path}")
                    : _answers.Dequeue();
            }
        }
        finally
        {
            Interlocked.Decrement(ref _asking);
        }
    }
}

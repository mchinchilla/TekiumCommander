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

    public ValueTask<ConflictAnswer> ConflictAsync(EntrySnapshot existing, EntrySnapshot incoming, CancellationToken cancellationToken)
    {
        Asked.Add((existing.Path.Path, incoming.Path.Path));
        if (_answers.Count == 0)
        {
            throw new InvalidOperationException($"Unexpected conflict: {existing.Path.Path} <- {incoming.Path.Path}");
        }

        return ValueTask.FromResult(_answers.Dequeue());
    }
}

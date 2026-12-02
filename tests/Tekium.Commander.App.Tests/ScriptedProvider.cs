using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.App.Tests;

/// <summary>Answers each <see cref="ListAsync"/> with the next scripted task, so tests control timing and outcome.</summary>
internal sealed class ScriptedProvider : IFileSystemProvider
{
    private readonly Queue<Task<ListResult>> _answers = new();

    public string Scheme => VfsPath.LocalScheme;

    public FileSystemCapabilities Capabilities => FileSystemCapabilities.None;

    /// <summary>Paths asked for, in order.</summary>
    public List<VfsPath> Requests { get; } = [];

    public void Answer(ListResult result) => _answers.Enqueue(Task.FromResult(result));

    public TaskCompletionSource<ListResult> AnswerLater()
    {
        var pending = new TaskCompletionSource<ListResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _answers.Enqueue(pending.Task);
        return pending;
    }

    public async ValueTask<ListResult> ListAsync(VfsPath path, CancellationToken cancellationToken)
    {
        Requests.Add(path);
        return await _answers.Dequeue();
    }
}

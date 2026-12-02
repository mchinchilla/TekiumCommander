using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;
using Xunit;

namespace Tekium.Commander.App.Tests;

/// <summary>
/// Answers each <see cref="ListAsync"/> with the next scripted task, so tests control timing and outcome. The panel asks
/// from the pool: a test that has two loads in flight waits (<see cref="WaitForRequestsAsync"/>) for the first to take
/// its answer before scripting the second, or the second may take the first one's.
/// </summary>
internal sealed class ScriptedProvider(string scheme = VfsPath.LocalScheme) : IFileSystemProvider
{
    private readonly Queue<Task<ListResult>> _answers = new();
    private readonly Queue<ListResult> _nameAnswers = new();

    public string Scheme => scheme;

    public FileSystemCapabilities Capabilities => FileSystemCapabilities.None;

    /// <summary>Paths asked for, in order.</summary>
    public List<VfsPath> Requests { get; } = [];

    /// <summary>Same as <c>Requests.Count</c>, readable from another thread (early loads ask from the pool).</summary>
    public int RequestCount;

    public void Answer(ListResult result)
    {
        lock (_answers)
        {
            _answers.Enqueue(Task.FromResult(result));
        }
    }

    /// <summary>Scripts the next <see cref="ListNamesAsync"/>; without one it behaves as the default (full listing).</summary>
    public void AnswerNames(ListResult result) => _nameAnswers.Enqueue(result);

    /// <summary>Names-first requests that were answered from <see cref="AnswerNames"/>.</summary>
    public int NameRequests { get; private set; }

    public TaskCompletionSource<ListResult> AnswerLater()
    {
        var pending = new TaskCompletionSource<ListResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_answers)
        {
            _answers.Enqueue(pending.Task);
        }

        return pending;
    }

    public ValueTask<ListResult> ListNamesAsync(VfsPath path, CancellationToken cancellationToken)
    {
        if (_nameAnswers.Count == 0)
        {
            return ListAsync(path, cancellationToken);
        }

        NameRequests++;
        return ValueTask.FromResult(_nameAnswers.Dequeue());
    }

    public async ValueTask<ListResult> ListAsync(VfsPath path, CancellationToken cancellationToken)
    {
        Task<ListResult> answer;
        lock (_answers)
        {
            Requests.Add(path);
            answer = _answers.Dequeue();
        }

        Interlocked.Increment(ref RequestCount);
        return await answer;
    }

    /// <summary>Waits until <see cref="ListAsync"/> has been asked <paramref name="count"/> times in all.</summary>
    public async Task WaitForRequestsAsync(int count)
    {
        for (int waited = 0; Volatile.Read(ref RequestCount) < count; waited++)
        {
            Assert.True(waited < 5000, $"the provider was asked {Volatile.Read(ref RequestCount)} times, not {count}");
            await Task.Delay(1, TestContext.Current.CancellationToken);
        }
    }

    public ValueTask<StatResult> StatAsync(VfsPath path, CancellationToken cancellationToken) =>
        ValueTask.FromResult<StatResult>(new NotFound(path));

    public ValueTask<OpenReadResult> OpenReadAsync(VfsPath path, CancellationToken cancellationToken) =>
        ValueTask.FromResult<OpenReadResult>(new NotFound(path));
}

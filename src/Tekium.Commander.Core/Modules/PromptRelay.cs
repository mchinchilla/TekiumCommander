using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Prompts;

namespace Tekium.Commander.Core.Modules;

/// <summary>
/// The <see cref="IUserPrompts"/> every module receives. Exists before any window, so a module can keep it: with no
/// window attached it declines; with one, it forwards, one question at a time across all modules (docs/adr/0022).
/// </summary>
internal sealed class PromptRelay : IUserPrompts
{
    private readonly Lock _gate = new();
    private Task _last = Task.CompletedTask;
    private volatile IUserPrompts? _target;

    /// <summary>The window that answers from now on.</summary>
    public void Attach(IUserPrompts target)
    {
        lock (_gate)
        {
            _target = target;
        }
    }

    /// <summary>The window is gone; questions are declined again.</summary>
    public void Detach(IUserPrompts target)
    {
        lock (_gate)
        {
            if (ReferenceEquals(_target, target))
            {
                _target = null;
            }
        }
    }

    public ValueTask<HostKeyAnswer> AskHostKeyAsync(HostKeyQuestion question, CancellationToken cancellationToken) =>
        OneAtATimeAsync<HostKeyAnswer>(
            async (target, token) => target is null ? new Declined() : await target.AskHostKeyAsync(question, token).ConfigureAwait(false),
            new Cancelled(),
            cancellationToken);

    public ValueTask<SecretAnswer> AskSecretAsync(SecretQuestion question, CancellationToken cancellationToken) =>
        OneAtATimeAsync<SecretAnswer>(
            async (target, token) => target is null ? new Declined() : await target.AskSecretAsync(question, token).ConfigureAwait(false),
            new Cancelled(),
            cancellationToken);

    /// <summary>
    /// Waits for the questions before this one, then asks. A question cancelled while waiting is never shown, and the
    /// one after it still waits for the one showing.
    /// </summary>
    private async ValueTask<T> OneAtATimeAsync<T>(Func<IUserPrompts?, CancellationToken, ValueTask<T>> ask, T cancelled, CancellationToken cancellationToken)
    {
        var mine = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task previous;
        lock (_gate)
        {
            previous = _last;
            _last = mine.Task;
        }

        Task turn = previous.WaitAsync(cancellationToken);
        await turn.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        if (!turn.IsCompletedSuccessfully)
        {
            _ = previous.ContinueWith(static (_, state) => ((TaskCompletionSource)state!).SetResult(), mine, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            return cancelled;
        }

        try
        {
            return await ask(_target, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            mine.SetResult();
        }
    }
}

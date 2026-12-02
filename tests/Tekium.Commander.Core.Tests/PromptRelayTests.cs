using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Prompts;
using Tekium.Commander.Core.Modules;
using Xunit;

namespace Tekium.Commander.Core.Tests;

public sealed class PromptRelayTests
{
    private static readonly VfsAuthority Server = VfsAuthority.TryCreate("ana", "example.com", 22, out VfsAuthority? a) ? a : throw new InvalidOperationException();
    private static readonly HostKeyQuestion KeyQuestion = new(Server, "ssh-ed25519", "SHA256:abc");
    private static readonly SecretQuestion PasswordQuestion = new(Server, SecretKind.Password, null);

    [Fact]
    public async Task WithNoWindowEveryQuestionIsDeclined()
    {
        var relay = new PromptRelay();

        Assert.IsType<Declined>((await relay.AskHostKeyAsync(KeyQuestion, CancellationToken.None)).Value);
        Assert.IsType<Declined>((await relay.AskSecretAsync(PasswordQuestion, CancellationToken.None)).Value);
    }

    [Fact]
    public async Task AnAttachedWindowAnswersAndADetachedOneNoLonger()
    {
        var relay = new PromptRelay();
        var window = new ScriptedPrompts();
        relay.Attach(window);

        window.Next.SetResult();
        Assert.Equal(new SecretGiven("pw"), (await relay.AskSecretAsync(PasswordQuestion, CancellationToken.None)).Value);
        Assert.Equal(new HostKeyTrusted(Remember: true), (await relay.AskHostKeyAsync(KeyQuestion, CancellationToken.None)).Value);

        relay.Detach(window);
        Assert.IsType<Declined>((await relay.AskSecretAsync(PasswordQuestion, CancellationToken.None)).Value);
    }

    [Fact]
    public async Task QuestionsAreAskedOneAtATime()
    {
        var relay = new PromptRelay();
        var window = new ScriptedPrompts();
        relay.Attach(window);

        Task<SecretAnswer> first = relay.AskSecretAsync(PasswordQuestion, CancellationToken.None).AsTask();
        Task<HostKeyAnswer> second = relay.AskHostKeyAsync(KeyQuestion, CancellationToken.None).AsTask();
        await Within(window.Asked);

        Assert.Equal(1, window.Showing);
        window.Next.SetResult();
        await Within(first);
        await Within(second);
        Assert.Equal(1, window.MostShowing);
        Assert.Equal(2, window.Count);
    }

    [Fact]
    public async Task ACancelledWaitingQuestionIsNeverShownAndDoesNotLetTheNextOneOverlap()
    {
        var relay = new PromptRelay();
        var window = new ScriptedPrompts();
        relay.Attach(window);
        using var cancel = new CancellationTokenSource();

        Task<SecretAnswer> first = relay.AskSecretAsync(PasswordQuestion, CancellationToken.None).AsTask();
        await Within(window.Asked);
        Task<SecretAnswer> waiting = relay.AskSecretAsync(PasswordQuestion, cancel.Token).AsTask();
        Task<HostKeyAnswer> third = relay.AskHostKeyAsync(KeyQuestion, CancellationToken.None).AsTask();
        await cancel.CancelAsync();

        Assert.IsType<Cancelled>((await Within(waiting)).Value);
        Assert.False(third.IsCompleted);   // still behind the first, which is showing
        window.Next.SetResult();
        await Within(first);
        await Within(third);
        Assert.Equal(1, window.MostShowing);
        Assert.Equal(2, window.Count);
    }

    /// <summary>A broken relay must fail the test, not hang it.</summary>
    private static Task Within(Task task) => task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

    private static Task<T> Within<T>(Task<T> task) => task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

    /// <summary>Answers once <see cref="Next"/> completes; counts how many questions show at the same time.</summary>
    private sealed class ScriptedPrompts : IUserPrompts
    {
        private int _showing;
        private int _count;
        private readonly TaskCompletionSource _asked = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Next { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Asked => _asked.Task;

        public int Showing => Volatile.Read(ref _showing);

        public int MostShowing { get; private set; }

        public int Count => Volatile.Read(ref _count);

        public async ValueTask<HostKeyAnswer> AskHostKeyAsync(HostKeyQuestion question, CancellationToken cancellationToken)
        {
            await ShowAsync();
            return new HostKeyTrusted(Remember: true);
        }

        public async ValueTask<SecretAnswer> AskSecretAsync(SecretQuestion question, CancellationToken cancellationToken)
        {
            await ShowAsync();
            return new SecretGiven("pw");
        }

        private async Task ShowAsync()
        {
            int now = Interlocked.Increment(ref _showing);
            Interlocked.Increment(ref _count);
            MostShowing = Math.Max(MostShowing, now);
            _asked.TrySetResult();
            await Next.Task;
            Interlocked.Decrement(ref _showing);
        }
    }
}

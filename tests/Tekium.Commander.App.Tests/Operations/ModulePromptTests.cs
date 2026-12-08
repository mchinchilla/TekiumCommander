using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Prompts;
using Tekium.Commander.App.Operations;
using Tekium.Commander.App.Views;
using Xunit;

namespace Tekium.Commander.App.Tests.Operations;

/// <summary>
/// A module's questions (a server key, a password) as real dialogs: asked from any thread, worded from the catalog,
/// trusting a key never the default, secrets masked (docs/adr/0021, 0022).
/// </summary>
public sealed class ModulePromptTests
{
    private static readonly VfsAuthority Server =
        VfsAuthority.TryCreate("ana", "files.example.com", 2222, out VfsAuthority? authority) ? authority : throw new InvalidOperationException();

    private static readonly HostKeyQuestion Key = new(Server, "ssh-ed25519", "SHA256:abcdefghijklmnopqrstuvwxyz0123456789ABCDEFG");

    [Fact]
    public Task TheHostKeyDialogShowsTheServerTheAlgorithmAndTheFingerprint() => WithOwner(async (owner, prompts) =>
    {
        Task<HostKeyAnswer> answer = AskFromThePool(() => prompts.AskHostKeyAsync(Key, CancellationToken.None));
        DialogWindow dialog = await WaitOpenAsync(owner);
        string[] texts = Texts(dialog);

        Assert.Equal("Unknown server", dialog.Title);
        Assert.Contains("ana@files.example.com:2222 is not known yet. Its ssh-ed25519 key has this fingerprint:", texts);
        Assert.Contains(Key.Fingerprint, texts);
        Press(dialog, PhysicalKey.Escape);
        Assert.IsType<Declined>((await answer).Value);
    });

    [Theory]
    [InlineData(PhysicalKey.Enter)]
    [InlineData(PhysicalKey.Escape)]
    public Task EnterAndEscBothDeclineAServerKey(PhysicalKey key) => WithOwner(async (owner, prompts) =>
    {
        Task<HostKeyAnswer> answer = AskFromThePool(() => prompts.AskHostKeyAsync(Key, CancellationToken.None));
        Press(await WaitOpenAsync(owner), key);

        Assert.IsType<Declined>((await answer).Value);
    });

    [Theory]
    [InlineData("Trust and remember", true)]
    [InlineData("Trust this time", false)]
    public Task TrustingIsADeliberateChoice(string label, bool remember) => WithOwner(async (owner, prompts) =>
    {
        Task<HostKeyAnswer> answer = AskFromThePool(() => prompts.AskHostKeyAsync(Key, CancellationToken.None));
        Choice(await WaitOpenAsync(owner), label).Command!.Execute(null);

        Assert.Equal(new HostKeyTrusted(remember), Assert.IsType<HostKeyTrusted>((await answer).Value));
    });

    [Fact]
    public Task APasswordIsTypedMaskedAndGivenAsTyped() => WithOwner(async (owner, prompts) =>
    {
        Task<SecretAnswer> answer = AskFromThePool(() => prompts.AskSecretAsync(new SecretQuestion(Server, SecretKind.Password, null), CancellationToken.None));
        DialogWindow dialog = await WaitOpenAsync(owner);
        TextBox box = dialog.FindControl<TextBox>("InputBox")!;

        Assert.Equal("Sign in", dialog.Title);
        Assert.Contains("Password for ana@files.example.com:2222:", Texts(dialog));
        Assert.DoesNotContain("That was not accepted. Try again.", Texts(dialog));
        Assert.True(box.IsFocused);
        Assert.Equal(string.Empty, box.Text);
        Assert.NotEqual('\0', box.PasswordChar);
        Assert.False(box.CanCopy);

        dialog.KeyTextInput("s3 cret");
        Press(dialog, PhysicalKey.Enter);

        Assert.Equal(new SecretGiven("s3 cret"), Assert.IsType<SecretGiven>((await answer).Value));
    });

    /// <summary>SSH has no empty password: OK and Enter wait for something typed (docs/adr/0055).</summary>
    [Fact]
    public Task AnEmptyPasswordCannotBeGiven() => WithOwner(async (owner, prompts) =>
    {
        Task<SecretAnswer> answer = AskFromThePool(() => prompts.AskSecretAsync(new SecretQuestion(Server, SecretKind.Password, null), CancellationToken.None));
        DialogWindow dialog = await WaitOpenAsync(owner);
        Button ok = dialog.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "OK");

        Assert.False(ok.IsEffectivelyEnabled);
        Press(dialog, PhysicalKey.Enter);
        Assert.False(answer.IsCompleted);
        Assert.True(dialog.IsVisible);

        dialog.KeyTextInput("x");
        Dispatcher.UIThread.RunJobs();
        Assert.True(ok.IsEffectivelyEnabled);
        Press(dialog, PhysicalKey.Enter);

        Assert.Equal(new SecretGiven("x"), Assert.IsType<SecretGiven>((await answer).Value));
    });

    [Fact]
    public Task APasswordAskedAgainSaysTheLastOneWasNotAccepted() => WithOwner(async (owner, prompts) =>
    {
        Task<SecretAnswer> answer = AskFromThePool(() => prompts.AskSecretAsync(new SecretQuestion(Server, SecretKind.Password, null) { Retry = true }, CancellationToken.None));
        DialogWindow dialog = await WaitOpenAsync(owner);

        Assert.Contains("That was not accepted. Try again.", Texts(dialog));
        Press(dialog, PhysicalKey.Escape);
        await answer;
    });

    [Fact]
    public Task AKeysPassphraseNamesTheFileAndEscDeclines() => WithOwner(async (owner, prompts) =>
    {
        Task<SecretAnswer> answer = AskFromThePool(() => prompts.AskSecretAsync(new SecretQuestion(Server, SecretKind.KeyPassphrase, "/home/ana/.ssh/id_ed25519"), CancellationToken.None));
        DialogWindow dialog = await WaitOpenAsync(owner);

        Assert.Contains("Passphrase of the key /home/ana/.ssh/id_ed25519:", Texts(dialog));
        dialog.KeyTextInput("typed");
        Press(dialog, PhysicalKey.Escape);

        Assert.IsType<Declined>((await answer).Value);
    });

    [Fact]
    public Task TheServersOwnWordsLoseControlAndDirectionCharacters() => WithOwner(async (owner, prompts) =>
    {
        const string Untrusted = "Code:\u001b[2J\nPassword for root@bank‮exe.txt";
        Task<SecretAnswer> answer = AskFromThePool(() => prompts.AskSecretAsync(new SecretQuestion(Server, SecretKind.ServerPrompt, Untrusted), CancellationToken.None));
        DialogWindow dialog = await WaitOpenAsync(owner);
        string[] texts = Texts(dialog);

        Assert.Contains("ana@files.example.com:2222 asks:", texts);
        Assert.Contains("Code: [2J Password for root@bank exe.txt", texts);
        Assert.DoesNotContain(texts, t => t.Contains('\u001b', StringComparison.Ordinal) || t.Contains('‮', StringComparison.Ordinal));
        Press(dialog, PhysicalKey.Escape);
        await answer;
    });

    [Fact]
    public Task ACancelledQuestionClosesAndAnswersCancelled() => WithOwner(async (owner, prompts) =>
    {
        using var cancel = new CancellationTokenSource();
        Task<SecretAnswer> answer = AskFromThePool(() => prompts.AskSecretAsync(new SecretQuestion(Server, SecretKind.Password, null), cancel.Token));
        await WaitOpenAsync(owner);

        await cancel.CancelAsync();
        await WindowHarness.Until(() => answer.IsCompleted);

        Assert.IsType<Cancelled>((await answer).Value);
        Assert.Empty(owner.OwnedWindows);
    });

    [Fact]
    public Task AModuleQuestionWaitsForTheOperationQuestionOnScreen() => WithOwner(async (owner, prompts) =>
    {
        Task<string?> name = prompts.AskFolderNameAsync();
        DialogWindow first = await WaitOpenAsync(owner);
        Task<SecretAnswer> answer = AskFromThePool(() => prompts.AskSecretAsync(new SecretQuestion(Server, SecretKind.Password, null), CancellationToken.None));
        await Task.Delay(50);
        Dispatcher.UIThread.RunJobs();
        Assert.Same(first, Assert.Single(owner.OwnedWindows));

        Press(first, PhysicalKey.Escape);
        await name;
        Press(await WaitOpenAsync(owner), PhysicalKey.Escape);
        Assert.IsType<Declined>((await answer).Value);
    });

    [Fact]
    public Task TheWindowAnswersModulesWhileShownAndDeclinesOnceClosed() => UiThread.Run(async () =>
    {
        var provider = new ScriptedProvider();
        provider.Answer(new Listed(Listings.With(Listings.Here, "a/")));
        provider.Answer(new Listed(Listings.With(Listings.Here, "a/")));
        var harness = new WindowHarness(provider, Listings.Here);
        var modules = harness.Catalog.Prompts;
        try
        {
            await harness.ShowAsync();
            Task<HostKeyAnswer> asked = AskFromThePool(() => modules.AskHostKeyAsync(Key, CancellationToken.None));
            DialogWindow dialog = await WaitOpenAsync(harness.Window);
            Choice(dialog, "Trust this time").Command!.Execute(null);
            Assert.IsType<HostKeyTrusted>((await asked).Value);
        }
        finally
        {
            harness.Dispose();
        }

        Assert.IsType<Declined>((await modules.AskHostKeyAsync(Key, CancellationToken.None)).Value);
    });

    private static Task<T> AskFromThePool<T>(Func<ValueTask<T>> ask) => Task.Run(async () => await ask());

    private static Task WithOwner(Func<Window, WindowPrompts, Task> body) => UiThread.Run(async () =>
    {
        var owner = new Window { Width = 800, Height = 600 };
        owner.Show();
        try
        {
            await body(owner, new WindowPrompts(owner, Formats.Invariant()));
        }
        finally
        {
            owner.Close();
        }
    });

    private static async Task<DialogWindow> WaitOpenAsync(Window owner)
    {
        await WindowHarness.Until(() => owner.OwnedWindows.Count == 1 && owner.OwnedWindows[0].IsVisible && owner.OwnedWindows[0].IsActive);
        return Assert.IsType<DialogWindow>(owner.OwnedWindows[0]);
    }

    private static string[] Texts(DialogWindow dialog) =>
        [.. dialog.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? string.Empty)];

    private static Button Choice(DialogWindow dialog, string label) =>
        dialog.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == label);

    private static void Press(Window window, PhysicalKey key)
    {
        window.KeyPressQwerty(key, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        if (window.IsVisible)
        {
            window.KeyReleaseQwerty(key, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
        }
    }
}

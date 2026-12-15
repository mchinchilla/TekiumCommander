using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Tekium.Commander.Abstractions;
using Tekium.Commander.App.Panels;
using Tekium.Commander.App.ViewModels;
using Tekium.Commander.App.Views;
using Tekium.Commander.FileSystem;
using Tekium.Commander.Testing;
using Xunit;

namespace Tekium.Commander.App.Tests.Operations;

/// <summary>
/// M5's acceptance on the real window (PLAN.md §3, docs/adr/0023): the SFTP plugin loaded from its folder, a panel
/// sent to an sftp:// address, the real dialogs answered, a real OpenSSH server. The plugin reads its OpenSSH files
/// from a temporary folder and no agent: never the user's ~/.ssh or ssh-agent (docs/adr/0021).
/// </summary>
[Collection(SftpEnvironment.Name)]
public sealed class SftpWindowTests : IDisposable
{
    private static readonly string Plugins = Path.Combine(AppContext.BaseDirectory, "sftp-plugins");
    private readonly string _folder = Directory.CreateTempSubdirectory("tekium-sftp-window-").FullName;
    private readonly string? _sshHomeBefore = Environment.GetEnvironmentVariable("TEKIUM_SSH_HOME");
    private readonly string? _agentBefore = Environment.GetEnvironmentVariable("TEKIUM_SSH_AUTH_SOCK");

    public SftpWindowTests()
    {
        Directory.CreateDirectory(Path.Combine(_folder, "ssh"));
        Directory.CreateDirectory(Path.Combine(_folder, "local"));
        Environment.SetEnvironmentVariable("TEKIUM_SSH_HOME", Path.Combine(_folder, "ssh"));
        Environment.SetEnvironmentVariable("TEKIUM_SSH_AUTH_SOCK", null);
    }

    /// <summary>
    /// Both panels go to the same server at once: one key question, one password question, one connection. The window
    /// keeps answering while it connects. Then a file comes down with F5.
    /// </summary>
    [Fact]
    public Task BothPanelsToAServerAskOnceThenAFileIsCopiedDown() => UiThread.Run(async () =>
    {
        using SshTestServer server = Started(await SshTestServer.StartAsync());
        server.Exec("sh", "-c", $"cd {SshTestServer.Home} && printf hello > hello.txt && mkdir docs");
        using var harness = new WindowHarness(new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs()), VfsPath.Local(Path.Combine(_folder, "local")), plugins: Plugins);
        var prompts = new ScriptedPrompts();
        harness.Operations.Prompts = prompts;
        await harness.ShowAsync();
        // The provider and its default port register one after the other: an address is only understood once both are in.
        await WindowHarness.Until(() => harness.Catalog.TryGetFileSystem("sftp", out _) && harness.Catalog.TryGetDefaultPort("sftp", out _));
        PanelViewModel left = harness.ViewModel.Left;
        PanelViewModel right = harness.ViewModel.Right;
        string address = $"sftp://{SshTestServer.User}@{SshTestServer.Host}:{server.Port}{SshTestServer.Home}";

        left.Location = address;
        right.Location = address;
        // Posted, as a key press in the path bar would be: its synchronous part runs in a measured UI job.
        Task<Task> leftGoing = Posted(left.GoToLocationAsync);
        Task<Task> rightGoing = Posted(right.GoToLocationAsync);

        (DialogWindow key, TimeSpan longestJob) = await WaitDialogAsync(harness.Window, () => State(left, server));
        Assert.True(longestJob < TimeSpan.FromMilliseconds(250), $"the UI thread was held {longestJob.TotalMilliseconds:F0} ms while connecting");
        Assert.Equal("Unknown server", key.Title);
        Assert.Contains("SHA256:" + server.HostKeyFingerprint, Texts(key));
        Choice(key, "Trust this time").Command!.Execute(null);

        (DialogWindow password, _) = await WaitDialogAsync(harness.Window, () => State(left, server));
        Assert.Equal("Sign in", password.Title);
        password.KeyTextInput(SshTestServer.Password);
        Press(password, PhysicalKey.Enter);

        await WindowHarness.Until(() => leftGoing.IsCompleted && leftGoing.Result.IsCompleted && rightGoing.IsCompleted && rightGoing.Result.IsCompleted);
        await left.Completed;
        await right.Completed;
        Assert.Empty(harness.Window.OwnedWindows);
        Assert.Equal(["docs", "hello.txt"], Names(left).Where(n => n != "..").Order(StringComparer.Ordinal));
        Assert.Equal(Names(left), Names(right));

        // Down to the local folder with F5, the target typed into the (scripted) copy question.
        await right.LoadAsync(VfsPath.Local(Path.Combine(_folder, "local")));
        Select(left, "hello.txt");
        prompts.Targets.Enqueue(Path.Combine(_folder, "local"));
        Press(harness.Window, PhysicalKey.F5);
        await harness.Operations.Settled;

        Assert.Equal("hello", await File.ReadAllTextAsync(Path.Combine(_folder, "local", "hello.txt"), TestContext.Current.CancellationToken));
        Assert.Empty(prompts.Reports);
    });

    [Fact]
    public Task ADeclinedKeyLeavesThePanelSayingSoAndNothingSent() => UiThread.Run(async () =>
    {
        using SshTestServer server = Started(await SshTestServer.StartAsync());
        using var harness = new WindowHarness(new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs()), VfsPath.Local(Path.Combine(_folder, "local")), plugins: Plugins);
        await harness.ShowAsync();
        // The provider and its default port register one after the other: an address is only understood once both are in.
        await WindowHarness.Until(() => harness.Catalog.TryGetFileSystem("sftp", out _) && harness.Catalog.TryGetDefaultPort("sftp", out _));
        PanelViewModel left = harness.ViewModel.Left;

        left.Location = $"sftp://{SshTestServer.User}@{SshTestServer.Host}:{server.Port}{SshTestServer.Home}";
        Task going = left.GoToLocationAsync();
        (DialogWindow key, _) = await WaitDialogAsync(harness.Window, () => State(left, server));
        Press(key, PhysicalKey.Enter);   // Enter declines: trusting is never the default
        await WindowHarness.Until(() => going.IsCompleted);

        Assert.IsType<PanelUnavailable>(left.State.Value);
        Assert.Equal("The server’s key was not trusted, so nothing was sent to it.", left.Message);
        Assert.Empty(harness.Window.OwnedWindows);
    });

    [Fact]
    public Task AWrongPasswordIsAskedAgainSayingSo() => UiThread.Run(async () =>
    {
        using SshTestServer server = Started(await SshTestServer.StartAsync());
        using var harness = new WindowHarness(new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs()), VfsPath.Local(Path.Combine(_folder, "local")), plugins: Plugins);
        await harness.ShowAsync();
        // The provider and its default port register one after the other: an address is only understood once both are in.
        await WindowHarness.Until(() => harness.Catalog.TryGetFileSystem("sftp", out _) && harness.Catalog.TryGetDefaultPort("sftp", out _));
        PanelViewModel left = harness.ViewModel.Left;

        left.Location = $"sftp://{SshTestServer.User}@{SshTestServer.Host}:{server.Port}{SshTestServer.Home}";
        Task going = left.GoToLocationAsync();
        Choice((await WaitDialogAsync(harness.Window, () => State(left, server))).Dialog, "Trust this time").Command!.Execute(null);
        DialogWindow first = (await WaitDialogAsync(harness.Window, () => State(left, server))).Dialog;
        Assert.DoesNotContain("That was not accepted. Try again.", Texts(first));
        first.KeyTextInput("wrong");
        Press(first, PhysicalKey.Enter);

        DialogWindow second = (await WaitDialogAsync(harness.Window, () => State(left, server))).Dialog;
        Assert.Contains("That was not accepted. Try again.", Texts(second));
        Assert.Equal(string.Empty, second.FindControl<TextBox>("InputBox")!.Text);
        second.KeyTextInput(SshTestServer.Password);
        Press(second, PhysicalKey.Enter);
        await WindowHarness.Until(() => going.IsCompleted);
        await left.Completed;

        Assert.IsType<PanelReady>(left.State.Value);
    });

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("TEKIUM_SSH_HOME", _sshHomeBefore);
        Environment.SetEnvironmentVariable("TEKIUM_SSH_AUTH_SOCK", _agentBefore);
        Directory.Delete(_folder, recursive: true);
    }

    /// <summary>
    /// Pumps the UI thread until a dialog is open and active, measuring the longest single run of UI work: a connect
    /// that blocked the UI thread would show up as one long run.
    /// </summary>
    private static async Task<(DialogWindow Dialog, TimeSpan LongestJob)> WaitDialogAsync(Window owner, Func<string> state)
    {
        TimeSpan longest = TimeSpan.Zero;
        long deadline = Stopwatch.GetTimestamp() + Stopwatch.Frequency * 30;
        while (!(owner.OwnedWindows.Count == 1 && owner.OwnedWindows[0] is DialogWindow { IsVisible: true, IsActive: true }))
        {
            if (Stopwatch.GetTimestamp() >= deadline)
            {
                // Once in CI (Ubuntu) the host key question never showed: say what the window and the server were doing.
                Assert.Fail($"no dialog within 30 s. Owned windows: {Owned(owner)}. {state()}");
            }

            long started = Stopwatch.GetTimestamp();
            Dispatcher.UIThread.RunJobs();
            TimeSpan job = Stopwatch.GetElapsedTime(started);
            longest = job > longest ? job : longest;
            await Task.Delay(5);
        }

        Dispatcher.UIThread.RunJobs();
        return ((DialogWindow)owner.OwnedWindows[0], longest);
    }

    private static string Owned(Window owner) =>
        owner.OwnedWindows.Count == 0
            ? "none"
            : string.Join(", ", owner.OwnedWindows.Select(w => $"{w.GetType().Name} '{w.Title}' visible={w.IsVisible} active={w.IsActive}"));

    private static string State(PanelViewModel panel, SshTestServer server) =>
        $"Panel: {panel.State.Value?.GetType().Name}, message '{panel.Message}'. sshd:\n{server.SshdLog()}";

    private static Task<Task> Posted(Func<Task> action)
    {
        var started = new TaskCompletionSource<Task>();
        Dispatcher.UIThread.Post(() => started.SetResult(action()));
        return started.Task;
    }

    private static string[] Names(PanelViewModel panel) => [.. panel.Rows.Select(r => r.Name)];

    private static void Select(PanelViewModel panel, string name)
    {
        int index = Array.IndexOf(Names(panel), name);
        Assert.True(index >= 0, $"no row '{name}'");
        panel.SelectedIndex = index;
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

    /// <summary>The server started, or the test skipped, never passed, with the reason (no Docker).</summary>
    private static SshTestServer Started((SshTestServer? Server, string? Problem) start)
    {
        if (start.Server is null)
        {
            Assert.Skip("No SSH test server: " + start.Problem);
        }

        return start.Server;
    }
}

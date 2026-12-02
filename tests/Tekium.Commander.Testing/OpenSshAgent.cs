using System.Diagnostics;

namespace Tekium.Commander.Testing;

/// <summary>
/// A real OpenSSH ssh-agent of the test's own, on a short socket path. Keys are added with SSH_AUTH_SOCK set to it on
/// every call: nothing reaches the user's agent (docs/adr/0021).
/// </summary>
internal sealed class OpenSshAgent : IDisposable
{
    private readonly string _folder;
    private readonly Process _agent;

    private OpenSshAgent(string folder, Process agent, string socketPath)
    {
        _folder = folder;
        _agent = agent;
        SocketPath = socketPath;
    }

    public string SocketPath { get; }

    /// <summary>Starts one, or returns null with the reason it could not.</summary>
    public static OpenSshAgent? TryStart(out string? problem)
    {
        string folder = Path.Combine(Path.GetTempPath(), "tkg-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        string socket = Path.Combine(folder, "s");
        var start = new ProcessStartInfo("ssh-agent") { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string argument in new[] { "-D", "-a", socket })
        {
            start.ArgumentList.Add(argument);
        }

        Process? agent;
        try
        {
            agent = Process.Start(start);
        }
        catch (System.ComponentModel.Win32Exception exception)
        {
            problem = "ssh-agent not found: " + exception.Message;
            Directory.Delete(folder, recursive: true);
            return null;
        }

        if (agent is null)
        {
            problem = "ssh-agent did not start";
            Directory.Delete(folder, recursive: true);
            return null;
        }

        for (int i = 0; i < 100 && !File.Exists(socket); i++)
        {
            Thread.Sleep(20);
        }

        problem = File.Exists(socket) ? null : "ssh-agent did not create its socket";
        var started = new OpenSshAgent(folder, agent, socket);
        if (problem is null)
        {
            return started;
        }

        started.Dispose();
        return null;
    }

    /// <summary>Adds a private key file (unencrypted) to this agent.</summary>
    public void Add(string keyFile)
    {
        var start = new ProcessStartInfo("ssh-add") { RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add(keyFile);
        start.Environment["SSH_AUTH_SOCK"] = SocketPath;
        start.Environment.Remove("SSH_ASKPASS");
        using Process process = Process.Start(start)!;
        string output = process.StandardError.ReadToEnd() + process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException("ssh-add failed: " + output);
        }
    }

    public void Dispose()
    {
        if (!_agent.HasExited)
        {
            _agent.Kill();
            _agent.WaitForExit();
        }

        _agent.Dispose();
        Directory.Delete(_folder, recursive: true);
    }
}

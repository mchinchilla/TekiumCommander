using System.Diagnostics;
using System.Globalization;
using System.Net.Sockets;
using System.Text;

namespace Tekium.Commander.Testing;

/// <summary>
/// A real OpenSSH server in a throwaway Docker container (docs/adr/0023): native image, a random port on 127.0.0.1, a
/// host key generated per server so its fingerprint is known. Without Docker, <c>StartAsync</c> says why and the
/// tests that need it are skipped, never passed.
/// </summary>
internal sealed class SshTestServer : IDisposable
{
    public const string User = "tester";
    public const string Password = "secret";
    public const string Home = "/home/tester";

    /// <summary>A folder on another file system in the server, where a rename from home cannot go.</summary>
    public const string OtherFileSystem = "/mnt/far";

    /// <summary>A 1 MB file system in the server: writing more fills it, as a full disk.</summary>
    public const string SmallFileSystem = "/mnt/small";
    private const string Image = "tekium-sftp-test";

    private readonly string _container;
    private readonly string _keys;

    private SshTestServer(string container, string keys, int port, string fingerprint)
    {
        _container = container;
        _keys = keys;
        Port = port;
        HostKeyFingerprint = fingerprint;
    }

    public static string Host => "127.0.0.1";

    public int Port { get; }

    /// <summary>SHA-256 of the host key, base64 without padding: the form OpenSSH and SSH.NET print.</summary>
    public string HostKeyFingerprint { get; }

    /// <summary>
    /// Starts a server: the server, or null and the reason it could not. Asynchronous from end to end (the docker and
    /// ssh-keygen processes, the wait for the greeting): tests start servers in parallel, and each start used to hold a
    /// pool thread for seconds, which on a small CI runner left the SSH client's own continuations waiting.
    /// </summary>
    /// <param name="sshdOptions">Extra sshd options, such as <c>-o MaxAuthTries=2</c>.</param>
    public static Task<(SshTestServer? Server, string? Problem)> StartAsync(params string[] sshdOptions) => StartAsync([], sshdOptions);

    /// <summary>A server that logs every SFTP request, for <see cref="SftpRequests"/>: for tests that count them.</summary>
    public static Task<(SshTestServer? Server, string? Problem)> StartTracedAsync() => StartAsync(["-e", "TEKIUM_SFTP_TRACE=1"], []);

    /// <summary>
    /// A server whose network can be slowed down (<see cref="AddLatency"/>): the container gets NET_ADMIN, for netem.
    /// Only for measurements.
    /// </summary>
    /// <param name="traceRequests">Also log every SFTP request, for <see cref="SftpRequests"/>.</param>
    public static Task<(SshTestServer? Server, string? Problem)> StartShapeableAsync(bool traceRequests = false) =>
        StartAsync(traceRequests ? ["--cap-add", "NET_ADMIN", "-e", "TEKIUM_SFTP_TRACE=1"] : ["--cap-add", "NET_ADMIN"], []);

    /// <summary>
    /// Delays every packet the server sends by <paramref name="milliseconds"/> (netem): a round trip gains that much,
    /// as over a WAN. Needs a server from <see cref="StartShapeableAsync"/>.
    /// </summary>
    public void AddLatency(int milliseconds) =>
        Assert(
            Run("docker", ["exec", _container, "tc", "qdisc", "replace", "dev", "eth0", "root", "netem", "delay", milliseconds.ToString(CultureInfo.InvariantCulture) + "ms"], out string output) == 0,
            output);

    private static async Task<(SshTestServer? Server, string? Problem)> StartAsync(string[] dockerOptions, string[] sshdOptions)
    {
        string keys = Path.Combine(Path.GetTempPath(), "tekium-ssh-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(keys);
        string container = "tekium-sftp-" + Guid.NewGuid().ToString("N")[..12];
        try
        {
            (int code, string output) = await RunAsync("docker", ["build", "-q", "-t", Image, Path.Combine(AppContext.BaseDirectory, "SshServer")]);
            if (code != 0)
            {
                return (null, "docker build failed or Docker is not available: " + output);
            }

            foreach (string[] keygen in (string[][])[
                ["-q", "-t", "ed25519", "-N", "", "-f", Path.Combine(keys, "host")],
                ["-q", "-t", "rsa", "-b", "2048", "-N", "", "-f", Path.Combine(keys, "host_rsa")],
                ["-l", "-E", "sha256", "-f", Path.Combine(keys, "host.pub")]])
            {
                (code, output) = await RunAsync("ssh-keygen", keygen);
                if (code != 0)
                {
                    return (null, "ssh-keygen failed: " + output);
                }
            }

            // "256 SHA256:<base64> comment (ED25519)"
            string fingerprint = output.Split(' ')[1]["SHA256:".Length..];
            (code, output) = await RunAsync("docker", ["run", "--rm", "-d", "--name", container, .. dockerOptions, "-p", "127.0.0.1::22", "--tmpfs", OtherFileSystem + ":mode=1777", "--tmpfs", SmallFileSystem + ":size=1m,mode=1777", "-v", keys + ":/keys:ro", Image, .. sshdOptions]);
            if (code == 0)
            {
                (code, output) = await RunAsync("docker", ["port", container, "22"]);
            }

            if (code != 0)
            {
                return (null, "docker run failed: " + output);
            }

            int port = int.Parse(output.Trim().Split('\n')[0].Split(':')[^1], CultureInfo.InvariantCulture);
            var server = new SshTestServer(container, keys, port, fingerprint);
            if (!await server.WaitForBannerAsync())
            {
                server.Dispose();
                return (null, "the SSH server did not answer");
            }

            return (server, null);
        }
        catch (System.ComponentModel.Win32Exception missing)
        {
            // The executable itself is missing: no Docker or no OpenSSH client on this machine.
            return (null, missing.Message);
        }
    }

    /// <summary>The server's public host key of a type ("ssh-ed25519" or "ssh-rsa"), as a known_hosts line names it
    /// after the host: "type base64".</summary>
    public string PublicKey(string type)
    {
        string file = type == "ssh-rsa" ? "host_rsa.pub" : "host.pub";
        string[] fields = File.ReadAllText(Path.Combine(_keys, file)).Split(' ');
        return fields[0] + " " + fields[1];
    }

    /// <summary>Lets a public key ("type base64 comment") sign in as the test user.</summary>
    public void Authorize(string publicKey) =>
        Exec("sh", "-c", $"mkdir -p {Home}/.ssh && chmod 700 {Home}/.ssh && echo '{publicKey.Trim()}' >> {Home}/.ssh/authorized_keys && chmod 600 {Home}/.ssh/authorized_keys");

    /// <summary>
    /// Gives the server a new ed25519 host key and restarts its listener (SIGHUP); open connections stay. Returns the
    /// new key's fingerprint, "SHA256:…".
    /// </summary>
    public string ReplaceHostKey()
    {
        const string Key = "/etc/ssh/ssh_host_ed25519_key";
        Assert(
            Run("docker", ["exec", _container, "sh", "-c", $"rm -f {Key} {Key}.pub && ssh-keygen -q -t ed25519 -N '' -f {Key} && kill -HUP $(cat /run/sshd.pid)"], out string output) == 0,
            output);
        Thread.Sleep(300);
        // Called from a synchronous callback (a host key question), so it waits here; nothing else starts servers then.
        Assert(WaitForBannerAsync().GetAwaiter().GetResult(), "sshd did not listen again after SIGHUP");
        Assert(Run("docker", ["exec", _container, "ssh-keygen", "-l", "-f", Key + ".pub"], out output) == 0, output);
        return output.Split(' ')[1];
    }

    /// <summary>Stops the server at once: every open connection drops, as when a network goes away.</summary>
    public void Kill() => Run("docker", ["kill", _container], out _);

    /// <summary>Freezes the server: connections stay open and nothing answers, as on a network that stalls.</summary>
    public void Pause() => Run("docker", ["pause", _container], out _);

    public void Unpause() => Run("docker", ["unpause", _container], out _);

    /// <summary>Runs a command in the server as the test user, for setup the provider has no call for (links).</summary>
    public string Exec(params string[] command)
    {
        Assert(Run("docker", ["exec", "-u", User, _container, .. command], out string output) == 0, output);
        return output;
    }

    /// <summary>What sshd said so far (it logs to the container's output, <c>-e</c>), last lines first cut: for a failure message.</summary>
    public string SshdLog(int lines = 20)
    {
        Run("docker", ["logs", "--tail", lines.ToString(CultureInfo.InvariantCulture), _container], out string output);
        return output;
    }

    /// <summary>The SFTP requests the server logged so far, one line each ("request N: …"), oldest first. Only on a
    /// server started with request tracing.</summary>
    public IReadOnlyList<string> SftpRequests()
    {
        Run("docker", ["exec", _container, "cat", "/var/log/messages"], out string output);
        List<string> requests = [];
        foreach (string line in output.Split('\n'))
        {
            int at = line.IndexOf("request ", StringComparison.Ordinal);
            // Each request logs itself ("request 7: open …") and its answer ("request 7: sent handle 0"): only the first.
            if (at >= 0 && line.AsSpan(at).Contains(": ", StringComparison.Ordinal) && !line.AsSpan(at).Contains(": sent ", StringComparison.Ordinal))
            {
                requests.Add(line[at..].Trim());
            }
        }

        return requests;
    }

    public void Dispose()
    {
        Run("docker", ["rm", "-f", _container], out _);
        Directory.Delete(_keys, recursive: true);
    }

    private static void Assert(bool condition, string output)
    {
        if (!condition)
        {
            throw new InvalidOperationException("Command in the test server failed: " + output);
        }
    }

    private async Task<bool> WaitForBannerAsync()
    {
        for (int attempt = 0; attempt < 100; attempt++)
        {
            try
            {
                using var client = new TcpClient();
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(1));
                await client.ConnectAsync(Host, Port, timeout.Token);
                NetworkStream stream = client.GetStream();
                byte[] buffer = new byte[4];
                if (await stream.ReadAtLeastAsync(buffer, 4, throwOnEndOfStream: false, timeout.Token) == 4 && Encoding.ASCII.GetString(buffer) == "SSH-")
                {
                    return true;
                }
            }
            catch (IOException)
            {
                // Port mapped before sshd listens: the connection is reset. Try again.
            }
            catch (SocketException)
            {
                // Not listening yet.
            }
            catch (OperationCanceledException)
            {
                // Connected, and no greeting within the second: try again.
            }

            await Task.Delay(100);
        }

        return false;
    }

    private static async Task<(int Code, string Output)> RunAsync(string file, string[] arguments)
    {
        var start = new ProcessStartInfo(file) { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(start)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (process.ExitCode, await output + await error);
    }

    private static int Run(string file, string[] arguments, out string output)
    {
        var start = new ProcessStartInfo(file) { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(start)!;
        Task<string> error = process.StandardError.ReadToEndAsync();
        output = process.StandardOutput.ReadToEnd() + error.GetAwaiter().GetResult();
        process.WaitForExit();
        return process.ExitCode;
    }
}

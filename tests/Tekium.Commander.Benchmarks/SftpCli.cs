using System.Diagnostics;

namespace Tekium.Commander.Benchmarks;

/// <summary>
/// OpenSSH's sftp client against the benchmark's server, with the benchmark's key and known_hosts only: -F /dev/null
/// ignores the user's ssh config, and no agent is asked.
/// </summary>
internal sealed class SftpCli(int port, string key, string knownHosts, string work)
{
    /// <summary>Runs one batch command; the time includes starting sftp and its handshake, like a user's run.</summary>
    /// <returns>Milliseconds.</returns>
    public double Batch(string command)
    {
        string batch = Path.Combine(work, "batch.txt");
        File.WriteAllText(batch, command + "\n");
        var start = new ProcessStartInfo("sftp") { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string argument in new[]
        {
            "-q", "-b", batch, "-F", "/dev/null", "-P", port.ToString(System.Globalization.CultureInfo.InvariantCulture), "-i", key,
            "-o", "IdentitiesOnly=yes", "-o", "IdentityAgent=none", "-o", "BatchMode=yes",
            "-o", "UserKnownHostsFile=" + knownHosts, "-o", "GlobalKnownHostsFile=/dev/null",
            "tester@127.0.0.1",
        })
        {
            start.ArgumentList.Add(argument);
        }

        long started = Stopwatch.GetTimestamp();
        using Process process = Process.Start(start)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        string error = process.StandardError.ReadToEnd();
        _ = output.GetAwaiter().GetResult();
        process.WaitForExit();
        double elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"sftp '{command}' exited with {process.ExitCode}: {error}");
        }

        return elapsed;
    }
}

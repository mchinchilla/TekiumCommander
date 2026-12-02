using System.Diagnostics;
using Xunit;

namespace Tekium.Commander.Plugin.Sftp.Tests;

/// <summary>Key files made with the system's ssh-keygen, in the test's own folder.</summary>
internal static class TestKeys
{
    /// <returns>The private key's path; the public key is next to it, with ".pub".</returns>
    public static string Generate(string folder, string name, string type, string passphrase = "")
    {
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, name);
        Run("-q", "-t", type, "-N", passphrase, "-C", "test", "-f", file);
        return file;
    }

    /// <summary>Encrypts an unencrypted key file in place.</summary>
    public static void Encrypt(string file, string passphrase) => Run("-q", "-p", "-P", "", "-N", passphrase, "-f", file);

    private static void Run(params string[] arguments)
    {
        var start = new ProcessStartInfo("ssh-keygen") { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(start)!;
        string output = process.StandardError.ReadToEnd() + process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, output);
    }
}

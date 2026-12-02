using System.Diagnostics.CodeAnalysis;
using Tekium.Commander.Testing;
using Xunit;

namespace Tekium.Commander.Plugin.Sftp.Tests;

/// <summary>One OpenSSH server for a test class; skipped, never passed, without Docker.</summary>
[SuppressMessage("Maintainability", "CA1515:Consider making public types internal", Justification = "A class fixture of a public test class must be public.")]
public sealed class ServerFixture : IDisposable
{
    private readonly SshTestServer? _server;
    private readonly string? _problem;

    public ServerFixture() => _server = SshTestServer.TryStart(out _problem);

    internal SshTestServer Server
    {
        get
        {
            if (_server is null)
            {
                Assert.Skip("No SSH test server: " + _problem);
            }

            return _server;
        }
    }

    public void Dispose() => _server?.Dispose();
}

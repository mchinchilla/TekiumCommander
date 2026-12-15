using System.Diagnostics.CodeAnalysis;
using Tekium.Commander.Testing;
using Xunit;

namespace Tekium.Commander.Plugin.Sftp.Tests;

/// <summary>One OpenSSH server for a test class; skipped, never passed, without Docker.</summary>
[SuppressMessage("Maintainability", "CA1515:Consider making public types internal", Justification = "A class fixture of a public test class must be public.")]
public sealed class ServerFixture : IAsyncLifetime
{
    private SshTestServer? _server;
    private string? _problem;

    public async ValueTask InitializeAsync() => (_server, _problem) = await SshTestServer.StartAsync();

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

    public ValueTask DisposeAsync()
    {
        _server?.Dispose();
        return ValueTask.CompletedTask;
    }
}

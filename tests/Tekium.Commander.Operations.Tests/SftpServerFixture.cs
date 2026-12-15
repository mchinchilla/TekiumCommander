using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Net.Sockets;
using Renci.SshNet;
using Renci.SshNet.Common;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Plugin.Sftp.Sessions;
using Xunit;

namespace Tekium.Commander.Operations.Tests;

/// <summary>
/// One OpenSSH server for a test class. Its connector signs in with the test password and trusts exactly the host key
/// the server was given, nothing else: the real connector, with known_hosts and questions, is the plugin's own.
/// </summary>
[SuppressMessage("Maintainability", "CA1515:Consider making public types internal", Justification = "A class fixture of a public test class must be public.")]
public sealed class SftpServerFixture : IAsyncLifetime
{
    private SshTestServer? _server;
    private string? _problem;

    public async ValueTask InitializeAsync() => (_server, _problem) = await SshTestServer.StartAsync();

    /// <summary>A server of its own, for a test that kills it.</summary>
    internal static async Task<SshTestServer> StartAnotherAsync() => Started(await SshTestServer.StartAsync());

    /// <summary>A server of its own whose network can be slowed down (<see cref="SshTestServer.AddLatency"/>).</summary>
    internal static async Task<SshTestServer> StartShapeableAsync() => Started(await SshTestServer.StartShapeableAsync());

    /// <summary>A server of its own that logs every SFTP request (<see cref="SshTestServer.SftpRequests"/>).</summary>
    internal static async Task<SshTestServer> StartTracedAsync() => Started(await SshTestServer.StartTracedAsync());

    private static SshTestServer Started((SshTestServer? Server, string? Problem) start) => start.Server ?? throw Skip(start.Problem);

    internal SshTestServer Server => _server ?? throw Skip();

    internal VfsAuthority Authority => AuthorityOf(Server);

    internal SftpConnector Connector => For(Server);

    /// <summary>Signs in to <paramref name="server"/> with the test password, trusting its host key and no other.</summary>
    internal static SftpConnector For(SshTestServer server) => (authority, cancellationToken) => ConnectAsync(server.HostKeyFingerprint, authority, null, cancellationToken);

    /// <summary>
    /// As <see cref="For(SshTestServer)"/>, and each attempt's outcome and duration goes to <paramref name="attempts"/>:
    /// a connector answers only with a reason, and a failure message needs the exception and how long it took.
    /// </summary>
    internal static SftpConnector For(SshTestServer server, ConcurrentQueue<string> attempts) =>
        (authority, cancellationToken) => ConnectAsync(server.HostKeyFingerprint, authority, attempts, cancellationToken);

    internal static VfsAuthority AuthorityOf(SshTestServer server) =>
        VfsAuthority.TryCreate(SshTestServer.User, SshTestServer.Host, server.Port, out VfsAuthority? authority) ? authority : throw new InvalidOperationException();

    public ValueTask DisposeAsync()
    {
        _server?.Dispose();
        return ValueTask.CompletedTask;
    }

    private InvalidOperationException Skip() => Skip(_problem);

    private static InvalidOperationException Skip(string? problem)
    {
        Assert.Skip("No SSH test server: " + problem);
        return new InvalidOperationException();
    }

    private static async Task<ConnectResult> ConnectAsync(string expected, VfsAuthority authority, ConcurrentQueue<string>? attempts, CancellationToken cancellationToken)
    {
        long started = Stopwatch.GetTimestamp();
        // Only where the outcome is reported: the pool's state goes with it (see PoolProbe).
        await using PoolProbe? probe = attempts is null ? null : new PoolProbe();
        var info = new ConnectionInfo(authority.Host, authority.Port, authority.User, new PasswordAuthenticationMethod(authority.User, SshTestServer.Password))
        {
            Timeout = TimeSpan.FromSeconds(10),
        };
#pragma warning disable CA2000 // On success the client passes to the sessions, which dispose it; on failure it is disposed here.
        var client = new SftpClient(info);
#pragma warning restore CA2000
        client.HostKeyReceived += (_, e) => e.CanTrust = e.FingerPrintSHA256 == expected;
        try
        {
            await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
            attempts?.Enqueue($"connected in {Stopwatch.GetElapsedTime(started).TotalSeconds:F1} s ({probe?.Report()})");
            return new Connected(client);
        }
        catch (SshAuthenticationException exception)
        {
            Report(attempts, started, exception, probe);
            client.Dispose();
            return new ConnectRefused(UnavailableReason.AuthenticationFailed);
        }
        catch (SshConnectionException exception)
        {
            Report(attempts, started, exception, probe);
            client.Dispose();
            return new ConnectRefused(UnavailableReason.HostKeyDeclined);
        }
        catch (Exception exception) when (exception is SocketException or SshOperationTimeoutException)
        {
            Report(attempts, started, exception, probe);
            client.Dispose();
            return new ConnectRefused(UnavailableReason.Unreachable);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The sessions shutting down while this still connects, as SshConnector answers it: a connector never
            // throws for an expected end (SftpConnector), and the sessions' disposal awaits this attempt.
            client.Dispose();
            return new Abstractions.Listing.Cancelled();
        }
    }

    private static void Report(ConcurrentQueue<string>? attempts, long started, Exception exception, PoolProbe? probe) =>
        attempts?.Enqueue($"{exception.GetType().Name} after {Stopwatch.GetElapsedTime(started).TotalSeconds:F1} s: {exception.Message} ({probe?.Report()})");
}

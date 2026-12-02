using System.Net.Sockets;
using Renci.SshNet;
using Renci.SshNet.Common;
using Renci.SshNet.Sftp;

namespace Tekium.Commander.Plugin.Sftp.Files;

/// <summary>
/// One SSH.NET exception, classified. SSH.NET reports every expected outcome by throwing, so this is the single place
/// that says which exceptions are expected (invariant 3): anything else is a bug and propagates. The exception types
/// were found by provoking each failure against a real OpenSSH server (docs/adr/0023), not from the documentation.
/// </summary>
internal readonly record struct SftpFailure(SftpFault Fault, int Code)
{
    /// <summary>
    /// Also SSH.NET's "the session is not open", thrown when a request is sent as the connection drops: expected only
    /// when the client is indeed no longer connected, a bug otherwise.
    /// </summary>
    public static bool IsExpected(Exception exception, SftpClient client) =>
        IsExpected(exception) || (exception is InvalidOperationException && !client.IsConnected);

    private static bool IsExpected(Exception exception) =>
        exception is SftpException
            or SshConnectionException
            or SshOperationTimeoutException
            or SocketException
            // A call in flight when the module shuts down and disposes its connection.
            or ObjectDisposedException
            or OperationCanceledException;

    public static SftpFailure Of(Exception exception) => exception switch
    {
        SftpPathNotFoundException => new(SftpFault.NotFound, (int)StatusCode.NoSuchFile),
        SftpPermissionDeniedException => new(SftpFault.Denied, (int)StatusCode.PermissionDenied),
        SftpException { StatusCode: StatusCode.NoConnection or StatusCode.ConnectionLost } lost => new(SftpFault.Lost, (int)lost.StatusCode),
        SftpException other => new(SftpFault.Failure, (int)other.StatusCode),
        OperationCanceledException => new(SftpFault.Cancelled, 0),
        SshConnectionException or SshOperationTimeoutException or SocketException or ObjectDisposedException => new(SftpFault.Lost, 0),
        InvalidOperationException => new(SftpFault.Lost, 0),   // only once IsExpected said the connection is gone
        _ => throw new InvalidOperationException("Not an expected SFTP failure.", exception),
    };
}

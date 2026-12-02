namespace Tekium.Commander.Abstractions.Files;

/// <summary>Why a file system is out of reach (<see cref="Unavailable"/>).</summary>
public enum UnavailableReason
{
    /// <summary>The server could not be reached: unknown name, refused or timed-out connection.</summary>
    Unreachable,

    /// <summary>The server refused every way of signing in that was tried.</summary>
    AuthenticationFailed,

    /// <summary>The server's key is not known and the user did not trust it.</summary>
    HostKeyDeclined,

    /// <summary>
    /// The server offered a key other than the one known for it. Refused without asking: it may be someone in between
    /// (docs/adr/0021).
    /// </summary>
    HostKeyChanged,

    /// <summary>The connection dropped while in use.</summary>
    ConnectionLost,
}

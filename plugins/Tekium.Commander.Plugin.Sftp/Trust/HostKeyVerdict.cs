namespace Tekium.Commander.Plugin.Sftp.Trust;

/// <summary>What the known keys say of the key a server offers (docs/adr/0021).</summary>
internal enum HostKeyVerdict
{
    /// <summary>It is one of the known keys.</summary>
    Trusted,

    /// <summary>No key is known for this server: the user is asked.</summary>
    Unknown,

    /// <summary>Keys are known for this server and this is not one of them, whatever its type: refused unasked.</summary>
    Changed,

    /// <summary>Marked <c>@revoked</c>: refused unasked.</summary>
    Revoked,
}

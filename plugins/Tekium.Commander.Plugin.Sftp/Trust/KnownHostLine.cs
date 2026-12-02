namespace Tekium.Commander.Plugin.Sftp.Trust;

/// <summary>One key line of a known_hosts file.</summary>
/// <param name="Hosts">The host patterns, comma-separated, or one hashed name.</param>
/// <param name="Revoked">Marked <c>@revoked</c>.</param>
/// <param name="Key">The public key blob.</param>
internal sealed record KnownHostLine(string Hosts, bool Revoked, byte[] Key);

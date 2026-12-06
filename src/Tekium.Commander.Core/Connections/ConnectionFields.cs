namespace Tekium.Commander.Core.Connections;

/// <summary>What the connections window's form holds, as typed (docs/adr/0052).</summary>
/// <param name="Scheme">The remote file system, such as sftp.</param>
/// <param name="Host">Server name or address; an IPv6 address with or without brackets.</param>
/// <param name="Port">Empty for the scheme's own.</param>
/// <param name="User">Empty for the local user's name, as in a typed address.</param>
/// <param name="Folder">Where to open; empty for the root.</param>
internal sealed record ConnectionFields(string Scheme, string Host, string Port, string User, string Folder);

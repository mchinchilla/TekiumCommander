using Tekium.Commander.Abstractions;

namespace Tekium.Commander.Plugin.Sftp.Sessions;

/// <summary>
/// Opens one authenticated connection: host key, credentials and their questions to the user live behind it
/// (docs/adr/0021). Never throws for an expected failure, and never trusts a host key it was not told to.
/// </summary>
/// <param name="authority">The server.</param>
/// <param name="cancellationToken">Cancelled when the module shuts down, not by one caller giving up.</param>
internal delegate Task<ConnectResult> SftpConnector(VfsAuthority authority, CancellationToken cancellationToken);

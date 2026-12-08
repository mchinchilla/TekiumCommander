using Tekium.Commander.Abstractions;

namespace Tekium.Commander.Core.Connections;

/// <summary>A server, as one remote file system knows it: its scheme and who and where (docs/adr/0055).</summary>
/// <param name="Scheme">The scheme, lowercase as every registered one.</param>
/// <param name="Authority">The server.</param>
internal sealed record RemoteServer(string Scheme, VfsAuthority Authority);

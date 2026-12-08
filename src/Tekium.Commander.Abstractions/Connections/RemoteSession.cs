namespace Tekium.Commander.Abstractions.Connections;

/// <summary>A server a module has a session with, or is connecting to (docs/adr/0055).</summary>
/// <param name="Authority">The server.</param>
/// <param name="IsConnected">Connected and signed in; false while still connecting (a question to the user may be open).</param>
public sealed record RemoteSession(VfsAuthority Authority, bool IsConnected);

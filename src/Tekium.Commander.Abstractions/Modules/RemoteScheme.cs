namespace Tekium.Commander.Abstractions.Modules;

/// <summary>
/// Paths of <paramref name="Scheme"/> name a server (<see cref="VfsPath.Authority"/>). Data only: the host fills in
/// <paramref name="DefaultPort"/> when an address is typed without one, so no plugin code runs to read an address
/// (docs/adr/0022).
/// </summary>
/// <param name="Scheme">The scheme of the provider that serves it, e.g. <c>sftp</c>.</param>
/// <param name="DefaultPort">1 to 65535.</param>
public readonly record struct RemoteScheme(string Scheme, int DefaultPort);

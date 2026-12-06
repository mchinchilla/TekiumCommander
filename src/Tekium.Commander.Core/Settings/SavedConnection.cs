using Tekium.Commander.Abstractions;

namespace Tekium.Commander.Core.Settings;

/// <summary>
/// A server the user keeps in the connections window (docs/adr/0052): the name they gave it and where it opens. Never a
/// password: those stay in memory for the session (docs/adr/0021).
/// </summary>
/// <param name="Name">What the list shows; not empty.</param>
/// <param name="Location">A location on a remote file system: it has a server, and is not inside an archive.</param>
internal sealed record SavedConnection(string Name, VfsPath Location);

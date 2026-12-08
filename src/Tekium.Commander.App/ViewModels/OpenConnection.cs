using Tekium.Commander.Abstractions;
using Tekium.Commander.Core.Connections;
using Tekium.Commander.Core.Paths;

namespace Tekium.Commander.App.ViewModels;

/// <summary>
/// A server in use (docs/adr/0055): a module holds a session with it or is connecting, or a panel or tab is on it.
/// Copied from what the module said: nothing of the module is kept.
/// </summary>
/// <param name="Server">The server.</param>
/// <param name="Title">The name it was saved under, or its address.</param>
/// <param name="State">Connected, connecting, or only a panel there, said in words.</param>
/// <param name="IsConnected">Whether a session is open.</param>
internal sealed record OpenConnection(RemoteServer Server, string Title, string State, bool IsConnected)
{
    /// <summary>As the path bar would show the server's root, without the root: <c>sftp://user@host:22</c>.</summary>
    public string Address { get; } = VfsPaths.Display(new VfsPath(Server.Scheme, "/") { Authority = Server.Authority }).TrimEnd('/');

    /// <summary>Saved under a name: the address shows under it, otherwise the title already is the address.</summary>
    public bool HasName => Title != Address;
}

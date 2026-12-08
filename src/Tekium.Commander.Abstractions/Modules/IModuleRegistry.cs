using Tekium.Commander.Abstractions.Connections;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Packing;
using Tekium.Commander.Abstractions.Prompts;
using Tekium.Commander.Abstractions.Viewing;

namespace Tekium.Commander.Abstractions.Modules;

/// <summary>
/// What a module can contribute, and what the host offers it. Grows with the milestones (commands, viewers, catalogs).
/// A module holding resources (connections, threads, timers) implements <see cref="IAsyncDisposable"/> on its
/// <see cref="ITekiumModule"/>: the host awaits it before unloading the plugin (docs/adr/0022).
/// </summary>
public interface IModuleRegistry
{
    /// <summary>Every loaded provider, including those of modules loaded later. Safe to keep for the module's life.</summary>
    IFileSystemLookup FileSystems { get; }

    /// <summary>Registers a file system provider for its <see cref="IFileSystemProvider.Scheme"/>.</summary>
    /// <param name="provider">The provider.</param>
    /// <returns>Whether the scheme was free.</returns>
    RegistrationResult AddFileSystem(IFileSystemProvider provider);

    /// <summary>Opens files ending in <see cref="ArchiveFormat.Suffix"/> as folders of a provider (docs/adr/0016).</summary>
    /// <param name="format">The suffix and the scheme that reads it.</param>
    /// <returns>Whether the suffix was free.</returns>
    /// <exception cref="ArgumentException">The suffix is not a dot followed by a name.</exception>
    RegistrationResult AddArchiveFormat(ArchiveFormat format);

    /// <summary>Marks a scheme as a remote file system, whose paths carry a server (docs/adr/0022).</summary>
    /// <param name="scheme">The scheme and its default port.</param>
    /// <returns>Whether the scheme was free as a remote scheme.</returns>
    /// <exception cref="ArgumentException">No scheme, or the port is not 1 to 65535.</exception>
    RegistrationResult AddRemoteScheme(RemoteScheme scheme);

    /// <summary>
    /// Offers a viewer for F3 (docs/adr/0035). Viewers coexist: for each file the most confident one opens it, so there
    /// is nothing to clash over (contract 0.8).
    /// </summary>
    /// <param name="viewer">The viewer.</param>
    void AddViewer(IFileViewer viewer);

    /// <summary>
    /// Offers an archive format to pack into (docs/adr/0042, contract 0.14). One packer a suffix: a second for the same
    /// suffix is refused.
    /// </summary>
    /// <param name="packer">The packer.</param>
    /// <returns>Whether the suffix was free.</returns>
    /// <exception cref="ArgumentException">The suffix is not a dot followed by a name, or the format has no name.</exception>
    RegistrationResult AddPacker(IArchivePacker packer);

    /// <summary>
    /// Offers servers for the connections window (docs/adr/0052, contract 0.15). Sources coexist: each shows under its
    /// own heading, and goes away with its module.
    /// </summary>
    /// <param name="source">The source.</param>
    void AddConnectionSource(IConnectionSource source);

    /// <summary>
    /// Lets the user see and end the sessions of a remote scheme (docs/adr/0055, contract 0.17). One per scheme: a
    /// second for the same scheme is refused.
    /// </summary>
    /// <param name="sessions">The sessions.</param>
    /// <returns>Whether the scheme was free.</returns>
    /// <exception cref="ArgumentException">No scheme.</exception>
    RegistrationResult AddRemoteSessions(IRemoteSessions sessions);

    /// <summary>
    /// Asks the user what only they can answer: trusting a server's key, a password or a passphrase. Safe to keep for
    /// the module's life; with no window to ask in, every question is declined (docs/adr/0022).
    /// </summary>
    IUserPrompts Prompts { get; }

    /// <summary>
    /// A folder of the module's own for what it keeps between sessions (the server keys the user trusted), created on
    /// demand by the module; null when the host keeps nothing on disk (tests), and the module then keeps it in memory.
    /// </summary>
    string? StorageDirectory { get; }
}

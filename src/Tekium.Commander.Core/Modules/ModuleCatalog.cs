using System.Diagnostics.CodeAnalysis;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Modules;
using Tekium.Commander.Abstractions.Prompts;
using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.Core.Paths;

namespace Tekium.Commander.Core.Modules;

/// <summary>
/// Loads modules and resolves what they contribute. Built-in modules and plugins go through the same path.
/// Scheme and suffix clashes are expected outcomes (<see cref="SchemeTaken"/>, <see cref="SuffixTaken"/>): the first
/// registration wins.
/// </summary>
/// <remarks>
/// Copy-on-write: lookups run on any thread (operations resolve providers on the pool) without a lock, against an
/// immutable snapshot; loading and unloading build a new one under a lock and publish it whole.
/// </remarks>
/// <param name="prompts">What every module asks the user through.</param>
/// <param name="storageRoot">Where each module gets a folder of its own; null keeps nothing on disk (tests).</param>
internal sealed class ModuleCatalog(PromptRelay prompts, string? storageRoot) : IFileSystemLookup, IRemoteSchemes
{
    private readonly Lock _gate = new();
    private volatile Snapshot _snapshot = new(
        new(StringComparer.OrdinalIgnoreCase), new(StringComparer.OrdinalIgnoreCase), new(StringComparer.OrdinalIgnoreCase), [], []);

    /// <summary>A catalog whose modules keep nothing on disk and whose questions are declined until a window attaches.</summary>
    public ModuleCatalog()
        : this(new PromptRelay(), null)
    {
    }

    private readonly string? _storageRoot = storageRoot;

    /// <summary>The questions modules ask; the window attaches to answer them.</summary>
    public PromptRelay Prompts => prompts;

    /// <summary>Ids of the loaded modules, in load order.</summary>
    public IReadOnlyList<string> ModuleIds => _snapshot.ModuleIds;

    /// <summary>The viewers offered for F3, in registration order (docs/adr/0035).</summary>
    public IReadOnlyList<RegisteredViewer> Viewers => _snapshot.Viewers;

    /// <summary>Lets <paramref name="module"/> register its contributions.</summary>
    /// <param name="module">The module to load.</param>
    public void Load(ITekiumModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        lock (_gate)
        {
            Snapshot current = _snapshot;
            _snapshot = current with { ModuleIds = [.. current.ModuleIds, module.Id] };
        }

        module.Register(new Scope(this, module.Id));
    }

    /// <summary>Removes a module and everything it registered, so a plugin can be unloaded.</summary>
    /// <param name="moduleId">The module's id.</param>
    /// <returns>Whether it was loaded.</returns>
    public bool Unload(string moduleId)
    {
        lock (_gate)
        {
            Snapshot current = _snapshot;
            int index = Array.IndexOf(current.ModuleIds, moduleId);
            if (index < 0)
            {
                return false;
            }

            _snapshot = new Snapshot(
                Without(current.FileSystems, moduleId),
                Without(current.Formats, moduleId),
                Without(current.Remotes, moduleId),
                Array.FindAll(current.Viewers, viewer => viewer.ModuleId != moduleId),
                [.. current.ModuleIds[..index], .. current.ModuleIds[(index + 1)..]]);
            return true;
        }
    }

    /// <summary>Provider registered for <paramref name="scheme"/>, if any.</summary>
    /// <param name="scheme">Scheme, case-insensitive.</param>
    /// <param name="provider">The provider when found.</param>
    /// <returns>Whether a provider serves the scheme.</returns>
    public bool TryGetFileSystem(string scheme, [NotNullWhen(true)] out IFileSystemProvider? provider)
    {
        if (_snapshot.FileSystems.TryGetValue(scheme, out Owned<IFileSystemProvider> registration))
        {
            provider = registration.Value;
            return true;
        }

        provider = null;
        return false;
    }

    /// <summary>The module whose provider serves <paramref name="scheme"/>, if any.</summary>
    /// <param name="scheme">Scheme, case-insensitive.</param>
    /// <param name="moduleId">The module when found.</param>
    /// <returns>Whether a provider serves the scheme.</returns>
    public bool TryGetOwner(string scheme, [NotNullWhen(true)] out string? moduleId)
    {
        if (_snapshot.FileSystems.TryGetValue(scheme, out Owned<IFileSystemProvider> registration))
        {
            moduleId = registration.OwnerModuleId;
            return true;
        }

        moduleId = null;
        return false;
    }

    bool IFileSystemLookup.TryGet(string scheme, [NotNullWhen(true)] out IFileSystemProvider? provider) => TryGetFileSystem(scheme, out provider);

    /// <summary>
    /// The scheme that opens a file named <paramref name="fileName"/> as a folder: the longest registered suffix it ends
    /// with, ignoring case, that leaves a name before it (docs/adr/0016).
    /// </summary>
    /// <param name="fileName">The file's name, without its folder.</param>
    /// <param name="scheme">The scheme when one matches.</param>
    /// <returns>Whether the file opens as an archive.</returns>
    public bool TryGetArchiveScheme(string fileName, [NotNullWhen(true)] out string? scheme)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        scheme = null;
        int longest = 0;
        foreach ((string suffix, Owned<string> registration) in _snapshot.Formats)
        {
            if (suffix.Length > longest && fileName.Length > suffix.Length && fileName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                longest = suffix.Length;
                scheme = registration.Value;
            }
        }

        return scheme is not null;
    }

    /// <summary>The port used for <paramref name="scheme"/> when none is typed, if it is a remote scheme (docs/adr/0022).</summary>
    public bool TryGetDefaultPort(string scheme, out int port)
    {
        if (_snapshot.Remotes.TryGetValue(scheme, out Owned<int> registration))
        {
            port = registration.Value;
            return true;
        }

        port = 0;
        return false;
    }

    private RegistrationResult AddRemoteScheme(string moduleId, RemoteScheme remote)
    {
        if (string.IsNullOrEmpty(remote.Scheme) || remote.DefaultPort is < 1 or > 65535)
        {
            throw new ArgumentException($"A remote scheme has a name and a port from 1 to 65535: '{remote.Scheme}', {remote.DefaultPort}.", nameof(remote));
        }

        lock (_gate)
        {
            Snapshot current = _snapshot;
            if (current.Remotes.TryGetValue(remote.Scheme, out Owned<int> existing))
            {
                return new SchemeTaken(remote.Scheme, existing.OwnerModuleId);
            }

            _snapshot = current with { Remotes = With(current.Remotes, remote.Scheme, new(remote.DefaultPort, moduleId)) };
            return new Registered();
        }
    }

    private RegistrationResult AddFileSystem(string moduleId, IFileSystemProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        lock (_gate)
        {
            Snapshot current = _snapshot;
            if (current.FileSystems.TryGetValue(provider.Scheme, out Owned<IFileSystemProvider> existing))
            {
                return new SchemeTaken(provider.Scheme, existing.OwnerModuleId);
            }

            _snapshot = current with { FileSystems = With(current.FileSystems, provider.Scheme, new(provider, moduleId)) };
            return new Registered();
        }
    }

    private RegistrationResult AddArchiveFormat(string moduleId, ArchiveFormat format)
    {
        string suffix = format.Suffix ?? string.Empty;
        if (suffix.Length < 2 || suffix[0] != '.' || suffix.AsSpan(1).IndexOfAny('/', '\\') >= 0 || string.IsNullOrEmpty(format.Scheme))
        {
            throw new ArgumentException($"An archive suffix is a dot and a name, with a scheme: '{suffix}'.", nameof(format));
        }

        lock (_gate)
        {
            Snapshot current = _snapshot;
            if (current.Formats.TryGetValue(suffix, out Owned<string> existing))
            {
                return new SuffixTaken(suffix, existing.OwnerModuleId);
            }

            _snapshot = current with { Formats = With(current.Formats, suffix, new(format.Scheme, moduleId)) };
            return new Registered();
        }
    }

    private void AddViewer(string moduleId, IFileViewer viewer)
    {
        ArgumentNullException.ThrowIfNull(viewer);
        lock (_gate)
        {
            Snapshot current = _snapshot;
            _snapshot = current with { Viewers = [.. current.Viewers, new RegisteredViewer(viewer, moduleId)] };
        }
    }

    private static Dictionary<string, Owned<T>> With<T>(Dictionary<string, Owned<T>> source, string key, Owned<T> value) =>
        new(source, StringComparer.OrdinalIgnoreCase) { [key] = value };

    private static Dictionary<string, Owned<T>> Without<T>(Dictionary<string, Owned<T>> source, string moduleId)
    {
        var copy = new Dictionary<string, Owned<T>>(source, StringComparer.OrdinalIgnoreCase);
        foreach ((string key, Owned<T> registration) in source)
        {
            if (registration.OwnerModuleId == moduleId)
            {
                copy.Remove(key);
            }
        }

        return copy;
    }

    /// <summary>Everything registered, published whole; never mutated after publication.</summary>
    private sealed record Snapshot(
        Dictionary<string, Owned<IFileSystemProvider>> FileSystems,
        Dictionary<string, Owned<string>> Formats,
        Dictionary<string, Owned<int>> Remotes,
        RegisteredViewer[] Viewers,
        string[] ModuleIds);

    private readonly record struct Owned<T>(T Value, string OwnerModuleId);

    /// <summary>The registry a single module sees; it attributes every contribution to that module.</summary>
    private sealed class Scope(ModuleCatalog catalog, string moduleId) : IModuleRegistry
    {
        public IFileSystemLookup FileSystems => catalog;

        public RegistrationResult AddFileSystem(IFileSystemProvider provider) => catalog.AddFileSystem(moduleId, provider);

        public RegistrationResult AddArchiveFormat(ArchiveFormat format) => catalog.AddArchiveFormat(moduleId, format);

        public RegistrationResult AddRemoteScheme(RemoteScheme scheme) => catalog.AddRemoteScheme(moduleId, scheme);

        public void AddViewer(IFileViewer viewer) => catalog.AddViewer(moduleId, viewer);

        public IUserPrompts Prompts => catalog.Prompts;

        public string? StorageDirectory => catalog._storageRoot is { } root ? Path.Combine(root, moduleId) : null;
    }
}

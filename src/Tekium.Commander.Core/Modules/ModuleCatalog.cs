using System.Diagnostics.CodeAnalysis;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Modules;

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
internal sealed class ModuleCatalog : IFileSystemLookup
{
    private readonly Lock _gate = new();
    private volatile Snapshot _snapshot = new(new(StringComparer.OrdinalIgnoreCase), new(StringComparer.OrdinalIgnoreCase), []);

    /// <summary>Ids of the loaded modules, in load order.</summary>
    public IReadOnlyList<string> ModuleIds => _snapshot.ModuleIds;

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
        string[] ModuleIds);

    private readonly record struct Owned<T>(T Value, string OwnerModuleId);

    /// <summary>The registry a single module sees; it attributes every contribution to that module.</summary>
    private sealed class Scope(ModuleCatalog catalog, string moduleId) : IModuleRegistry
    {
        public IFileSystemLookup FileSystems => catalog;

        public RegistrationResult AddFileSystem(IFileSystemProvider provider) => catalog.AddFileSystem(moduleId, provider);

        public RegistrationResult AddArchiveFormat(ArchiveFormat format) => catalog.AddArchiveFormat(moduleId, format);
    }
}

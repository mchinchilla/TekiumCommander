using System.Diagnostics.CodeAnalysis;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Modules;

namespace Tekium.Commander.Core.Modules;

/// <summary>
/// Loads modules and resolves what they contribute. Built-in modules and plugins go through the same path.
/// Scheme clashes are an expected outcome (<see cref="SchemeTaken"/>): the first registration wins.
/// </summary>
internal sealed class ModuleCatalog
{
    private readonly Dictionary<string, Registration> _fileSystems = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _moduleIds = [];

    /// <summary>Ids of the loaded modules, in load order.</summary>
    public IReadOnlyList<string> ModuleIds => _moduleIds;

    /// <summary>Lets <paramref name="module"/> register its contributions.</summary>
    /// <param name="module">The module to load.</param>
    public void Load(ITekiumModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        _moduleIds.Add(module.Id);
        module.Register(new Scope(this, module.Id));
    }

    /// <summary>Provider registered for <paramref name="scheme"/>, if any.</summary>
    /// <param name="scheme">Scheme, case-insensitive.</param>
    /// <param name="provider">The provider when found.</param>
    /// <returns>Whether a provider serves the scheme.</returns>
    public bool TryGetFileSystem(string scheme, [NotNullWhen(true)] out IFileSystemProvider? provider)
    {
        if (_fileSystems.TryGetValue(scheme, out Registration registration))
        {
            provider = registration.Provider;
            return true;
        }

        provider = null;
        return false;
    }

    private RegistrationResult AddFileSystem(string moduleId, IFileSystemProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        if (_fileSystems.TryGetValue(provider.Scheme, out Registration existing))
        {
            return new SchemeTaken(provider.Scheme, existing.OwnerModuleId);
        }

        _fileSystems.Add(provider.Scheme, new Registration(provider, moduleId));
        return new Registered();
    }

    private readonly record struct Registration(IFileSystemProvider Provider, string OwnerModuleId);

    /// <summary>The registry a single module sees; it attributes every contribution to that module.</summary>
    private sealed class Scope(ModuleCatalog catalog, string moduleId) : IModuleRegistry
    {
        public RegistrationResult AddFileSystem(IFileSystemProvider provider) => catalog.AddFileSystem(moduleId, provider);
    }
}

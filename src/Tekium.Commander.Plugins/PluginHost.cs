using System.Diagnostics.CodeAnalysis;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Modules;
using Tekium.Commander.Core.Modules;

namespace Tekium.Commander.Plugins;

/// <summary>
/// Loads plugins from their folders into collectible contexts and feeds their modules to the same catalog as the
/// built-in ones (docs/adr/0005, 0015). Every outcome is a result: a bad or buggy plugin never takes the host down.
/// </summary>
/// <param name="catalog">Where plugin modules register.</param>
/// <param name="contract">The contract version this host offers; tests vary it to exercise refusals.</param>
internal sealed class PluginHost(ModuleCatalog catalog, Version contract)
{
    /// <summary>A host offering the contract it was built with.</summary>
    public PluginHost(ModuleCatalog catalog)
        : this(catalog, new Version(ContractVersion.Major, ContractVersion.Minor))
    {
    }

    /// <summary>The manifest's file name, in each plugin's folder.</summary>
    public const string ManifestName = "tekium-plugin.json";

    private readonly Lock _gate = new();
    private readonly Dictionary<string, Loaded> _loaded = new(StringComparer.Ordinal);

    /// <summary>Ids of the loaded plugins.</summary>
    public IReadOnlyList<string> LoadedIds
    {
        get
        {
            lock (_gate)
            {
                return [.. _loaded.Keys];
            }
        }
    }

    /// <summary>
    /// Loads every plugin folder directly under each of <paramref name="directories"/>, in that order and by name
    /// within each. An id already loaded from an earlier one is refused: the app passes its bundled plugins first, so a
    /// loose copy in the user's folder never shadows signed code (docs/adr/0025 §2).
    /// </summary>
    /// <returns>One result per folder; none for a directory that does not exist.</returns>
    public List<PluginLoadResult> LoadAll(params ReadOnlySpan<string> directories)
    {
        List<PluginLoadResult> results = [];
        foreach (string directory in directories)
        {
            if (!Directory.Exists(directory))
            {
                continue;
            }

            string[] folders = Directory.GetDirectories(directory);
            Array.Sort(folders, StringComparer.Ordinal);
            foreach (string folder in folders)
            {
                results.Add(Load(folder));
            }
        }

        return results;
    }

    /// <summary>Loads the plugin in <paramref name="folder"/>.</summary>
    public PluginLoadResult Load(string folder)
    {
        string manifestPath = Path.Combine(folder, ManifestName);
        if (!File.Exists(manifestPath))
        {
            return new PluginInvalid(folder, PluginProblem.MissingManifest);
        }

        if (Read(manifestPath) is not { Id: { Length: > 0 } id, Assembly: { Length: > 0 } assemblyName, Module: { Length: > 0 } moduleType })
        {
            return new PluginInvalid(folder, PluginProblem.MalformedManifest);
        }

        // Only a file name: a manifest must not point outside its own folder.
        string assemblyPath = Path.Combine(folder, Path.GetFileName(assemblyName));
        if (!File.Exists(assemblyPath))
        {
            return new PluginInvalid(folder, PluginProblem.MissingAssembly);
        }

        if (ContractReference(assemblyPath) is not { } built)
        {
            return new PluginInvalid(folder, PluginProblem.NotAPlugin);
        }

        if (!ContractCompatibility.Accepts(contract.Major, contract.Minor, built.Major, built.Minor))
        {
            return new PluginIncompatible(id, built.Major, built.Minor);
        }

        lock (_gate)
        {
            if (_loaded.ContainsKey(id) || catalog.ModuleIds.Contains(id))
            {
                return new PluginInvalid(folder, PluginProblem.DuplicateId);
            }

            var context = new PluginLoadContext(Path.GetFullPath(assemblyPath));
            if (Start(context, Path.GetFullPath(assemblyPath), moduleType, id, out ITekiumModule? module) is { } failure)
            {
                context.Unload();
                return failure;
            }

            _loaded.Add(id, new Loaded(context, module!));
            return new PluginLoaded(id);
        }
    }

    /// <summary>How long a module may take to shut down before its plugin is unloaded anyway.</summary>
    public TimeSpan ShutdownTimeout { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Removes the plugin's module from the catalog, lets it shut down (<see cref="IAsyncDisposable"/>: close its
    /// connections, stop its threads and timers) and unloads its context (docs/adr/0022). The caller must first let go
    /// of anything the plugin gave it (a panel inside one of its paths, an open handle); the returned reference tells
    /// whether it did. A shutdown that throws or hangs is reported, never thrown, and does not stop the unload.
    /// </summary>
    public async Task<PluginUnloadResult> UnloadAsync(string id)
    {
        Loaded? loaded;
        lock (_gate)
        {
            if (!_loaded.Remove(id, out loaded))
            {
                return new PluginNotLoaded(id);
            }

            // First out of the catalog: no new call reaches the module while it shuts down.
            catalog.Unload(id);
        }

        string? problem = await ShutDownAsync(loaded).ConfigureAwait(false);
        return new PluginUnloading(Release(loaded), problem);
    }

    /// <summary>The plugin's own code runs here, as in <see cref="Start"/>: whatever it throws is its bug, reported.</summary>
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Plugin boundary: a module's shutdown that throws is its bug, reported so the host keeps running and still unloads it (docs/adr/0022).")]
    private async Task<string?> ShutDownAsync(Loaded loaded)
    {
        if (loaded.TakeModule() is not IAsyncDisposable module)
        {
            return null;
        }

        try
        {
            await module.DisposeAsync().AsTask().WaitAsync(ShutdownTimeout).ConfigureAwait(false);
            return null;
        }
        catch (TimeoutException)
        {
            return $"did not shut down within {ShutdownTimeout.TotalSeconds:F0} s";
        }
        catch (Exception exception)
        {
            return exception.GetType().Name + ": " + exception.Message;
        }
    }

    /// <summary>Kept out of line so no local of the caller roots the context after it returns.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference Release(Loaded loaded)
    {
        var reference = new WeakReference(loaded.Context, trackResurrection: false);
        loaded.Context.Unload();
        return reference;
    }

    /// <summary>The plugin's own code runs here: creating its module and letting it register.</summary>
    /// <returns>Null when it loaded; otherwise why not.</returns>
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Plugin boundary: whatever a plugin's code throws is its bug, reported as PluginFailed so the host keeps running (docs/adr/0015).")]
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Plugins are loaded by name at run time; the host is not trimmed (PLAN.md §3).")]
    [UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "Same: the module type is only known from the manifest.")]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private PluginFailed? Start(PluginLoadContext context, string assemblyPath, string moduleType, string id, out ITekiumModule? started)
    {
        started = null;
        bool registered = false;
        try
        {
            Type? type = context.LoadFromAssemblyPath(assemblyPath).GetType(moduleType, throwOnError: false);
            if (type is null || !typeof(ITekiumModule).IsAssignableFrom(type))
            {
                return new PluginFailed(id, $"no module type '{moduleType}'");
            }

            if (Activator.CreateInstance(type) is not ITekiumModule module || module.Id != id)
            {
                return new PluginFailed(id, "the module's id does not match the manifest");
            }

            registered = true;
            catalog.Load(module);
            started = module;
            return null;
        }
        catch (Exception exception)
        {
            if (registered)
            {
                catalog.Unload(id);
            }

            return new PluginFailed(id, exception.GetType().Name + ": " + exception.Message);
        }
    }

    /// <summary>
    /// The contract version the plugin was compiled against, from its assembly reference, read as metadata: nothing in
    /// the file runs. Null when it is not an assembly or does not reference the contract.
    /// </summary>
    private static Version? ContractReference(string assemblyPath)
    {
        try
        {
            using FileStream stream = File.OpenRead(assemblyPath);
            using var pe = new PEReader(stream);
            if (!pe.HasMetadata)
            {
                return null;
            }

            MetadataReader metadata = pe.GetMetadataReader();
            string contractName = typeof(ContractVersion).Assembly.GetName().Name!;
            foreach (AssemblyReferenceHandle handle in metadata.AssemblyReferences)
            {
                AssemblyReference reference = metadata.GetAssemblyReference(handle);
                if (metadata.StringComparer.Equals(reference.Name, contractName))
                {
                    return reference.Version;
                }
            }

            return null;
        }
        catch (Exception exception) when (exception is BadImageFormatException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static PluginManifest? Read(string path)
    {
        try
        {
            using FileStream stream = File.OpenRead(path);
            return JsonSerializer.Deserialize(stream, PluginManifestJson.Default.PluginManifest);
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private sealed class Loaded(PluginLoadContext context, ITekiumModule module)
    {
        private ITekiumModule? _module = module;

        public PluginLoadContext Context { get; } = context;

        /// <summary>The module, once: after shutdown nothing here keeps it.</summary>
        public ITekiumModule? TakeModule() => Interlocked.Exchange(ref _module, null);
    }
}

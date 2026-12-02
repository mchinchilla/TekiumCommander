using System.Reflection;
using System.Runtime.Loader;

namespace Tekium.Commander.Plugins;

/// <summary>
/// One plugin's assemblies, collectible so the plugin can be unloaded. The contract always comes from the host: two
/// copies of a contract type would never cast to each other (invariant 6).
/// </summary>
internal sealed class PluginLoadContext(string mainAssembly) : AssemblyLoadContext(Path.GetFileNameWithoutExtension(mainAssembly), isCollectible: true)
{
    /// <summary>Assemblies a plugin shares with the host instead of loading its own copy.</summary>
    public static readonly string[] Shared = ["Tekium.Commander.Abstractions"];

    private readonly AssemblyDependencyResolver _resolver = new(mainAssembly);

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        if (Array.IndexOf(Shared, assemblyName.Name) >= 0)
        {
            return null;   // the default context's copy
        }

        string? path = _resolver.ResolveAssemblyToPath(assemblyName);
        return path is null ? null : LoadFromAssemblyPath(path);
    }

    protected override nint LoadUnmanagedDll(string unmanagedDllName)
    {
        string? path = _resolver.ResolveUnmanagedDllToPath(unmanagedDllName);
        return path is null ? 0 : LoadUnmanagedDllFromPath(path);
    }
}

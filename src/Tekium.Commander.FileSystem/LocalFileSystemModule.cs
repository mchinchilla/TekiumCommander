using System.Diagnostics;
using Tekium.Commander.Abstractions.Modules;

namespace Tekium.Commander.FileSystem;

/// <summary>Built-in module for the local disk. Registered through the same contract as any plugin.</summary>
internal sealed class LocalFileSystemModule : ITekiumModule
{
    public string Id => "tekium.filesystem.local";

    public void Register(IModuleRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        RegistrationResult result = registry.AddFileSystem(new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs(), DirectoryReaders.NamesForCurrentOs()));
        if (result.Value is SchemeTaken taken)
        {
            // Without the local disk the app is unusable: say so loudly in the log (never translated).
            Trace.TraceError("module {0}: scheme '{1}' already registered by {2}", Id, taken.Scheme, taken.OwnerModuleId);
        }
    }
}

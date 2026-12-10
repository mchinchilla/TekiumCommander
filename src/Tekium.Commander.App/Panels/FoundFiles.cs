using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Core.Modules;
using Tekium.Commander.Operations.Search;

namespace Tekium.Commander.App.Panels;

/// <summary>
/// The found files folders of a catalog (docs/adr/0060): the app registers them itself, the first time a search is fed
/// to a tab. They are no adapter (invariant 5): a list of entries that live in the other file systems.
/// </summary>
internal static class FoundFiles
{
    private static readonly Lock Gate = new();

    /// <summary>The found files folders <paramref name="catalog"/> serves, if any were ever fed.</summary>
    public static FoundFileSystem? In(ModuleCatalog catalog) =>
        catalog.TryGetFileSystem(FoundFileSystem.SchemeName, out IFileSystemProvider? provider) ? provider as FoundFileSystem : null;

    /// <summary>The same, registering them when the catalog has none yet.</summary>
    public static FoundFileSystem Ensure(ModuleCatalog catalog)
    {
        lock (Gate)
        {
            if (In(catalog) is { } found)
            {
                return found;
            }

            var created = new FoundFileSystem(catalog);
            catalog.Load(new FoundModule(created));
            return created;
        }
    }
}

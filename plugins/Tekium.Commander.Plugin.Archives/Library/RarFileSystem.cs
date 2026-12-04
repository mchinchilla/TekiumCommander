using Tekium.Commander.Abstractions.Modules;

namespace Tekium.Commander.Plugin.Archives.Library;

/// <summary>Scheme <c>rar</c>: a RAR archive, version 4 or 5, as a read-only folder tree (docs/adr/0043).</summary>
internal sealed class RarFileSystem(IFileSystemLookup fileSystems) : LibraryFileSystem(fileSystems)
{
    public const string SchemeName = "rar";

    public override string Scheme => SchemeName;

    protected override LibrarySession NewSession() => new RarSession();
}

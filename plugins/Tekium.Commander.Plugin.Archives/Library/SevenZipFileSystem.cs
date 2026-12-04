using Tekium.Commander.Abstractions.Modules;

namespace Tekium.Commander.Plugin.Archives.Library;

/// <summary>Scheme <c>7z</c>: a 7z archive as a read-only folder tree (docs/adr/0043).</summary>
internal sealed class SevenZipFileSystem(IFileSystemLookup fileSystems) : LibraryFileSystem(fileSystems)
{
    public const string SchemeName = "7z";

    public override string Scheme => SchemeName;

    protected override LibrarySession NewSession() => new SevenZipSession();
}

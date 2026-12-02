namespace Tekium.Commander.Abstractions;

/// <summary>A location inside a virtual file system: the provider's scheme plus a provider-specific path.</summary>
/// <param name="Scheme">Provider scheme, e.g. <c>file</c>, <c>zip</c>, <c>sftp</c>. Never translated.</param>
/// <param name="Path">Path as the provider understands it.</param>
public readonly record struct VfsPath(string Scheme, string Path)
{
    /// <summary>Scheme of the local file system provider.</summary>
    public const string LocalScheme = "file";

    /// <summary>Creates a path on the local file system.</summary>
    /// <param name="path">Absolute OS path.</param>
    /// <returns>The path under <see cref="LocalScheme"/>.</returns>
    public static VfsPath Local(string path) => new(LocalScheme, path);

    /// <inheritdoc />
    public override string ToString() => string.Concat(Scheme, "://", Path);
}

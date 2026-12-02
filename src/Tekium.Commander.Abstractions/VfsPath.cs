namespace Tekium.Commander.Abstractions;

/// <summary>A location inside a virtual file system: the provider's scheme plus a provider-specific path.</summary>
/// <param name="Scheme">Provider scheme, e.g. <c>file</c>, <c>zip</c>, <c>sftp</c>. Never translated.</param>
/// <param name="Path">Path as the provider understands it.</param>
public readonly record struct VfsPath(string Scheme, string Path)
{
    /// <summary>Scheme of the local file system provider.</summary>
    public const string LocalScheme = "file";

    /// <summary>
    /// The file this path lives inside, for a file opened as a folder (a <c>.zip</c>); null for a file system of its
    /// own. Moving within the archive (<c>with { Path = ... }</c>) keeps it (docs/adr/0016).
    /// </summary>
    public VfsContainer? Container { get; init; }

    /// <summary>
    /// The server and account, for a remote file system (<c>sftp</c>); null for local paths and archives. Moving
    /// within the file system (<c>with { Path = ... }</c>) keeps it (docs/adr/0022).
    /// </summary>
    public VfsAuthority? Authority { get; init; }

    /// <summary>Creates a path on the local file system.</summary>
    /// <param name="path">Absolute OS path.</param>
    /// <returns>The path under <see cref="LocalScheme"/>.</returns>
    public static VfsPath Local(string path) => new(LocalScheme, path);

    /// <summary>The root of <paramref name="file"/> opened as a folder by the provider of <paramref name="scheme"/>.</summary>
    /// <param name="file">The archive, in whatever file system holds it.</param>
    /// <param name="scheme">The scheme of the format that opens it.</param>
    /// <returns>Path <c>/</c> inside the archive.</returns>
    public static VfsPath Inside(VfsPath file, string scheme) => new(scheme, "/") { Container = new VfsContainer(file) };

    /// <inheritdoc />
    public override string ToString() =>
        Container is null
            ? string.Concat(Scheme, "://", Authority?.ToString(), Path)
            : string.Concat(Container.File.ToString(), "!", Scheme, "://", Path);
}

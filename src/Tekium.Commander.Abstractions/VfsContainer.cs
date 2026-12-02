namespace Tekium.Commander.Abstractions;

/// <summary>
/// The file a <see cref="VfsPath"/> lives inside. A class so a path can hold the full path of its archive, which can
/// itself be inside another archive or on any provider (docs/adr/0016).
/// </summary>
/// <param name="File">The archive file.</param>
public sealed record VfsContainer(VfsPath File);

using Tekium.Commander.Abstractions;

namespace Tekium.Commander.Operations;

/// <summary>Pack entries into a new archive (docs/adr/0042). Its name's suffix says the format.</summary>
/// <param name="Sources">Entries to pack, files or folders; each goes in under its own name.</param>
/// <param name="Archive">The archive to create.</param>
internal readonly record struct PackRequest(IReadOnlyList<VfsPath> Sources, VfsPath Archive);

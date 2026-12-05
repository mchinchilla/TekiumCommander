using Tekium.Commander.Abstractions;
using Tekium.Commander.Core.Packing;

namespace Tekium.Commander.Operations;

/// <summary>Pack entries into a new archive (docs/adr/0042). Its name's suffix says the format.</summary>
/// <param name="Sources">Entries to pack, files or folders; each goes in under its own name.</param>
/// <param name="Archive">The archive to create.</param>
/// <param name="Exclude">macOS metadata left out silently, at any depth, sources included (docs/adr/0047).</param>
internal readonly record struct PackRequest(IReadOnlyList<VfsPath> Sources, VfsPath Archive, PackExclusions Exclude = default);

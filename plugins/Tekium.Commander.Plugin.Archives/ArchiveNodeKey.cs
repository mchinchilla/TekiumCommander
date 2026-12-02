namespace Tekium.Commander.Plugin.Archives;

/// <summary>A node's place in its archive tree: its folder and its own name (docs/adr/0017).</summary>
internal readonly record struct ArchiveNodeKey(int Parent, string Name);

namespace Tekium.Commander.Plugin.Archives.Zip;

/// <summary>
/// A node's place in the tree: its folder and its own name. Keyed this way, the index holds each name once, so its
/// size follows the archive's; full paths as keys would grow with depth times length (a 64 KB name of "a/a/a/...").
/// </summary>
internal readonly record struct ZipNodeKey(int Parent, string Name);

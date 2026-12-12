using Tekium.Commander.Abstractions;

namespace Tekium.Commander.Operations;

/// <summary>Two files of one name, one in each panel's folder, to compare by content (docs/adr/0063 §6).</summary>
/// <param name="Left">The left panel's file.</param>
/// <param name="Right">The right panel's file of the same name.</param>
internal readonly record struct ComparePair(VfsPath Left, VfsPath Right);

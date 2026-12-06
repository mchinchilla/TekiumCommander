using Tekium.Commander.Abstractions;

namespace Tekium.Commander.Operations;

/// <summary>
/// Shift+F6 (docs/adr/0053): give one entry a new name in its folder. One rename that never replaces: a taken name is
/// refused, never overwritten, and a rename the provider cannot do is never turned into a copy.
/// </summary>
/// <param name="Source">The entry as it is named now.</param>
/// <param name="Target">The same folder, the new name.</param>
internal readonly record struct RenameRequest(VfsPath Source, VfsPath Target);

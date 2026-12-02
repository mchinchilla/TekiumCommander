using Tekium.Commander.Abstractions;

namespace Tekium.Commander.Operations;

/// <summary>Delete entries: to the trash (undoable) or permanently.</summary>
/// <param name="Items">Entries to delete. Folders go with their content; links go, never what they point to.</param>
/// <param name="Permanent">Skip the trash. Not undoable.</param>
internal readonly record struct DeleteRequest(IReadOnlyList<VfsPath> Items, bool Permanent);

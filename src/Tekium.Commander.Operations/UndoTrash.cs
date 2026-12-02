using Tekium.Commander.Abstractions.Files;

namespace Tekium.Commander.Operations;

/// <summary>Restore an entry from the trash.</summary>
internal readonly record struct UndoTrash(TrashedEntry Entry);

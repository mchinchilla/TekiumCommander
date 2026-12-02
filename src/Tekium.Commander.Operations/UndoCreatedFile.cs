using Tekium.Commander.Abstractions.Files;

namespace Tekium.Commander.Operations;

/// <summary>Remove a file the operation created, if it is still as it was left.</summary>
internal readonly record struct UndoCreatedFile(EntrySnapshot Created);

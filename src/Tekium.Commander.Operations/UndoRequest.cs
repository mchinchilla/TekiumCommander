namespace Tekium.Commander.Operations;

/// <summary>Reverse what an earlier operation did, as far as it can be reversed.</summary>
/// <param name="Journal">What that operation recorded.</param>
internal readonly record struct UndoRequest(UndoJournal Journal);

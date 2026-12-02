namespace Tekium.Commander.Operations;

/// <summary>
/// What an operation changed, in order, so undo can play it backwards. Kept also for cancelled operations: what was done
/// before the cancel can still be undone.
/// </summary>
internal sealed class UndoJournal
{
    /// <summary>Reversible changes, oldest first.</summary>
    public List<UndoStep> Steps { get; } = [];

    /// <summary>Changes undo cannot reverse, to tell the user.</summary>
    public List<NotUndoable> Lost { get; } = [];

    /// <summary>Nothing to undo and nothing to report.</summary>
    public bool IsEmpty => Steps.Count == 0 && Lost.Count == 0;
}

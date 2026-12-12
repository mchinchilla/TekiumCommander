using Tekium.Commander.Operations.Comparing;

namespace Tekium.Commander.Operations;

/// <summary>What an operation did. Only exceptions are listed per entry; successes are counted.</summary>
internal sealed class OperationReport
{
    /// <summary>How it ended.</summary>
    public OperationEnd End { get; set; }

    /// <summary>Files and folders handled successfully.</summary>
    public int Done { get; set; }

    /// <summary>Entries left alone, and why.</summary>
    public List<ItemSkipped> Skipped { get; } = [];

    /// <summary>Entries that failed, and why.</summary>
    public List<ItemFailed> Failed { get; } = [];

    /// <summary>Undo only: changes the undone operation recorded as not reversible, reported back to the user.</summary>
    public List<NotUndoable> NotUndone { get; } = [];

    /// <summary>
    /// A comparison only (docs/adr/0062): what it found about the content; null when it was stopped or a file could not
    /// be read, which <see cref="Failed"/> then says.
    /// </summary>
    public ContentComparison? Comparison { get; set; }

    /// <summary>What undo can reverse.</summary>
    public UndoJournal Journal { get; } = new();
}

using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Core.Transfers;

/// <summary>
/// Decides conflicts for one operation and remembers an answer given "for all" (docs/adr/0013). Guards that protect
/// data (the same file, a file against a folder) come before any standing answer. Not thread-safe: one per operation.
/// </summary>
public sealed class ConflictPolicy
{
    private ConflictAction? _forAll;

    /// <summary>Decides a conflict from the entries alone, or asks.</summary>
    /// <param name="existing">What is at the target.</param>
    /// <param name="incoming">What would be written there.</param>
    /// <returns>The decision; <see cref="AskUser"/> when the user has to answer.</returns>
    public ConflictDecision Decide(in EntrySnapshot existing, in EntrySnapshot incoming)
    {
        if (Guard(existing, incoming) is { } guarded)
        {
            return guarded;
        }

        return _forAll is { } action ? Apply(action, existing, incoming) : new AskUser();
    }

    /// <summary>Applies the user's answer to this conflict and, if it is for all, to the later ones.</summary>
    /// <param name="answer">The user's answer.</param>
    /// <param name="existing">What is at the target.</param>
    /// <param name="incoming">What would be written there.</param>
    /// <returns>The decision for this conflict.</returns>
    public ConflictDecision Answer(ConflictAnswer answer, in EntrySnapshot existing, in EntrySnapshot incoming)
    {
        if (answer.ForAll)
        {
            _forAll = answer.Action;
        }

        return Guard(existing, incoming) ?? Apply(answer.Action, existing, incoming);
    }

    private static ConflictDecision? Guard(in EntrySnapshot existing, in EntrySnapshot incoming)
    {
        if (existing.Identity is { } a && incoming.Identity is { } b && a == b)
        {
            return new SameEntry();
        }

        bool existingIsFolder = existing.Kind == FileEntryKind.Directory;
        bool incomingIsFolder = incoming.Kind == FileEntryKind.Directory;
        if (existingIsFolder && incomingIsFolder)
        {
            return new MergeDirectories();
        }

        // A link is never merged into or overwritten by a folder: following it would write outside the target.
        if (existingIsFolder || incomingIsFolder || existing.Kind != incoming.Kind)
        {
            return new KindMismatch();
        }

        return null;
    }

    private static ConflictDecision Apply(ConflictAction action, in EntrySnapshot existing, in EntrySnapshot incoming) => action switch
    {
        ConflictAction.Overwrite => new OverwriteExisting(),
        ConflictAction.OverwriteOlder when existing.LastWriteUtcTicks < incoming.LastWriteUtcTicks => new OverwriteExisting(),
        ConflictAction.OverwriteOlder => new SkipIncoming(),
        ConflictAction.Skip => new SkipIncoming(),
        ConflictAction.Rename => new RenameIncoming(),
        ConflictAction.Cancel => new CancelOperation(),
        _ => throw new ArgumentOutOfRangeException(nameof(action), action, null),
    };
}

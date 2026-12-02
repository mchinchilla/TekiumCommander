namespace Tekium.Commander.Operations;

/// <summary>Why a change cannot be reversed (docs/adr/0013).</summary>
internal enum NotUndoableReason
{
    /// <summary>An existing file was replaced; its old content is not kept.</summary>
    Overwritten,

    /// <summary>Deleted without the trash.</summary>
    DeletedPermanently,
}

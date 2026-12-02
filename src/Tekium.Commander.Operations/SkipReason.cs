namespace Tekium.Commander.Operations;

/// <summary>Why an entry was left alone. Skips are reported, never silent.</summary>
internal enum SkipReason
{
    /// <summary>The user chose to keep the existing entry.</summary>
    ConflictSkipped,

    /// <summary>Source and target are the same file.</summary>
    SameEntry,

    /// <summary>A file against a folder or a link: never overwritten.</summary>
    KindMismatch,

    /// <summary>A folder cannot go inside itself.</summary>
    IntoItself,

    /// <summary>Links are not copied yet (docs/adr/0013); the entry is listed so nothing goes missing silently.</summary>
    Link,

    /// <summary>Undo: the entry changed after the operation, so removing it would lose that change.</summary>
    ChangedSince,

    /// <summary>Undo: a folder the operation created now holds entries it did not put there.</summary>
    NoLongerEmpty,

    /// <summary>Undo: something else now occupies the original place.</summary>
    PlaceTaken,
}

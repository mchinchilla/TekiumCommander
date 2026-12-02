namespace Tekium.Commander.Abstractions.Indexing;

/// <summary>Kind of change reported by the OS watcher.</summary>
public enum FsChangeKind
{
    /// <summary>Entry created.</summary>
    Created = 0,

    /// <summary>Entry deleted.</summary>
    Deleted = 1,

    /// <summary>Entry renamed or moved.</summary>
    Renamed = 2,

    /// <summary>Events were lost; the subtree must be rescanned.</summary>
    Overflow = 3,
}

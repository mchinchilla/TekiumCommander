namespace Tekium.Commander.Abstractions.Indexing;

/// <summary>Freshness of the index.</summary>
public enum IndexState
{
    /// <summary>No index; search must walk the tree.</summary>
    Unavailable = 0,

    /// <summary>Reconciling with the disk; results may be stale and the UI says so.</summary>
    Cold = 1,

    /// <summary>In sync.</summary>
    Warm = 2,
}

namespace Tekium.Commander.Core.Diffing;

/// <summary>What a row of the side-by-side view shows (docs/adr/0064).</summary>
internal enum DiffRowKind : byte
{
    /// <summary>The same line on both sides.</summary>
    Same,

    /// <summary>A line on each side, different.</summary>
    Changed,

    /// <summary>A line only on the left: the right has nothing there.</summary>
    Deleted,

    /// <summary>A line only on the right.</summary>
    Inserted,
}

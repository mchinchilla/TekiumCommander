namespace Tekium.Commander.Abstractions.Packing;

/// <summary>The file held more or fewer bytes than its <see cref="PackEntry.Size"/>: it changed while being packed.</summary>
/// <param name="Expected">The size it was added with.</param>
/// <param name="Read">What was read before the difference showed: at least one more byte, or the end, early.</param>
public readonly record struct ContentChanged(long Expected, long Read);

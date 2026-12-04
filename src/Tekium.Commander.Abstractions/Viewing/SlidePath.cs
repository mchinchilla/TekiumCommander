namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>
/// One path of a <see cref="SlideGeometry"/>. It is filled even-odd: a ring drawn inside a ring is a hole, whichever way
/// round each goes.
/// </summary>
/// <param name="Commands">Its segments, in points from the bounds' top left corner.</param>
public sealed record SlidePath(ReadOnlyMemory<PathCommand> Commands)
{
    /// <summary>Whether the element's fill fills it.</summary>
    public bool Filled { get; init; } = true;

    /// <summary>Whether the element's outline draws it.</summary>
    public bool Stroked { get; init; } = true;

    /// <summary>
    /// How much its fill darkens (below 1) or lightens (above 1) the element's: some shapes shade a part of themselves.
    /// </summary>
    public double Shade { get; init; } = 1;
}

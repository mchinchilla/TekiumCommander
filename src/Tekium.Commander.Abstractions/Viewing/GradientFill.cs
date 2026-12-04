namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>Colours blending into each other across the filled area.</summary>
/// <param name="Stops">At least two, by position.</param>
/// <param name="Angle">For a linear blend, its direction: clockwise in degrees from left to right.</param>
public sealed record GradientFill(IReadOnlyList<GradientStop> Stops, double Angle)
{
    /// <summary>Blends out from <see cref="Center"/> instead of across.</summary>
    public bool Radial { get; init; }

    /// <summary>
    /// Where a radial blend starts, as a fraction of the area's width and height: (0.5, 0.5) is its centre, (0, 1) its
    /// bottom start corner. The blend reaches its last colour at the farthest corner.
    /// </summary>
    public (double X, double Y) Center { get; init; } = (0.5, 0.5);
}

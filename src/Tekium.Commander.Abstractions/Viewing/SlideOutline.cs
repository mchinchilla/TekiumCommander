namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>A line: an element's outline, a table's rule.</summary>
/// <param name="Color">As 0xAARRGGBB.</param>
/// <param name="Width">In points.</param>
public readonly record struct SlideOutline(uint Color, double Width)
{
    /// <summary>Dashes and gaps as multiples of the width, alternating; null for a solid line.</summary>
    public IReadOnlyList<double>? Dashes { get; init; }

    /// <summary>An arrow head where the line starts.</summary>
    public bool StartArrow { get; init; }

    /// <summary>An arrow head where the line ends.</summary>
    public bool EndArrow { get; init; }
}

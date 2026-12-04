namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>Space inside an element's bounds, in points, by physical side: a slide is laid out as drawn.</summary>
/// <param name="Left">From the left edge.</param>
/// <param name="Top">From the top edge.</param>
/// <param name="Right">From the right edge.</param>
/// <param name="Bottom">From the bottom edge.</param>
public readonly record struct SlideInsets(double Left, double Top, double Right, double Bottom);

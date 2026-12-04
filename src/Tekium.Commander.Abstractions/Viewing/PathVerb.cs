namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>What a <see cref="PathCommand"/> does. Arcs come as cubic curves.</summary>
#pragma warning disable CA1028 // byte on purpose: paths come by the thousand.
public enum PathVerb : byte
#pragma warning restore CA1028
{
    /// <summary>Starts a figure at a point.</summary>
    MoveTo,

    /// <summary>A straight line to a point.</summary>
    LineTo,

    /// <summary>A quadratic Bézier curve.</summary>
    QuadraticTo,

    /// <summary>A cubic Bézier curve.</summary>
    CubicTo,

    /// <summary>A straight line back to the figure's start, closing it.</summary>
    Close,
}

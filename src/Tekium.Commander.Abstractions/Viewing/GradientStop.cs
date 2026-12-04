namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>A colour at one point of a <see cref="GradientFill"/>.</summary>
/// <param name="Offset">From 0, the start, to 1, the end.</param>
/// <param name="Color">As 0xAARRGGBB.</param>
public readonly record struct GradientStop(double Offset, uint Color);

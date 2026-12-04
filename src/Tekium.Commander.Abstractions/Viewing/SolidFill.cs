namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>One colour.</summary>
/// <param name="Color">As 0xAARRGGBB, its transparency in the alpha.</param>
public readonly record struct SolidFill(uint Color);

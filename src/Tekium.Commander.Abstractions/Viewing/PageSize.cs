namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>A page's size in points (1/72 inch), upright: any rotation the document asks for already applied.</summary>
/// <param name="Width">Width in points.</param>
/// <param name="Height">Height in points.</param>
public readonly record struct PageSize(double Width, double Height);

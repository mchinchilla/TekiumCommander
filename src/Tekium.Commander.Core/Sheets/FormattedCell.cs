namespace Tekium.Commander.Core.Sheets;

/// <summary>A cell's value as it is shown.</summary>
/// <param name="Text">The text to draw.</param>
/// <param name="Color">The colour its format gives it (<c>[Red]</c>), as 0xAARRGGBB; null to keep the cell's own.</param>
internal readonly record struct FormattedCell(string Text, uint? Color);

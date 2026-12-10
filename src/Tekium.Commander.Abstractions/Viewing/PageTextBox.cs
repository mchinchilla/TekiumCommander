namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>Where a character is drawn on a page, in points from its top left corner. All zero for one not drawn.</summary>
/// <param name="Left">Its left edge.</param>
/// <param name="Top">Its top edge.</param>
/// <param name="Right">Its right edge.</param>
/// <param name="Bottom">Its bottom edge.</param>
public readonly record struct PageTextBox(float Left, float Top, float Right, float Bottom)
{
    /// <summary>Whether it covers nothing: a character the page does not draw.</summary>
    public bool IsEmpty => Right <= Left || Bottom <= Top;
}

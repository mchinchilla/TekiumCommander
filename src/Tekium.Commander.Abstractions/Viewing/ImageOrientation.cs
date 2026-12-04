using System.Diagnostics.CodeAnalysis;

namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>
/// How the stored pixels turn into the picture as taken, with the values of the EXIF Orientation tag. The name says
/// what the viewer does to the stored pixels to show them upright.
/// </summary>
[SuppressMessage(
    "Design",
    "CA1008:Enums should have zero value",
    Justification = "The values are the EXIF tag's, which has no 0; a reader maps anything outside 1–8 to Normal.")]
public enum ImageOrientation
{
    /// <summary>As stored.</summary>
    Normal = 1,

    /// <summary>Mirrored left to right.</summary>
    FlipHorizontal = 2,

    /// <summary>Turned half a turn.</summary>
    Rotate180 = 3,

    /// <summary>Mirrored top to bottom.</summary>
    FlipVertical = 4,

    /// <summary>Mirrored along the top-left to bottom-right diagonal.</summary>
    Transpose = 5,

    /// <summary>Turned a quarter turn clockwise.</summary>
    Rotate90 = 6,

    /// <summary>Mirrored along the top-right to bottom-left diagonal.</summary>
    Transverse = 7,

    /// <summary>Turned a quarter turn counterclockwise.</summary>
    Rotate270 = 8,
}

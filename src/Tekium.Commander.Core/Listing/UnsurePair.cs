namespace Tekium.Commander.Core.Listing;

/// <summary>
/// A pair of files of the same size that compare folders by content (docs/adr/0063 §6) must read before it can tell
/// whether they differ.
/// </summary>
/// <param name="Left">View position in the left panel.</param>
/// <param name="Right">View position in the right panel.</param>
/// <param name="Newer">1 when the left one is newer, -1 the right one, 0 the same time: see <see cref="FolderComparer.MarksOf"/>.</param>
internal readonly record struct UnsurePair(int Left, int Right, int Newer);

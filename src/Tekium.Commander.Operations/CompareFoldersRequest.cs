namespace Tekium.Commander.Operations;

/// <summary>
/// Compare folders by content (docs/adr/0063 §6): reads each pair byte for byte, one pair after another. The answers
/// are in <see cref="OperationReport.Comparisons"/>, in the order of <paramref name="Pairs"/>.
/// </summary>
/// <param name="Pairs">The pairs of the same size, as the listings gave it.</param>
/// <param name="Bytes">The size of one file of each pair, summed: what the progress counts to.</param>
internal readonly record struct CompareFoldersRequest(IReadOnlyList<ComparePair> Pairs, long Bytes);

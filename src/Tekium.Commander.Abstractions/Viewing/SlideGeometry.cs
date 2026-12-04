namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>An element's outline as paths in its bounds, already worked out from the file's preset or custom geometry.</summary>
/// <param name="Paths">Drawn in order.</param>
public sealed record SlideGeometry(IReadOnlyList<SlidePath> Paths);

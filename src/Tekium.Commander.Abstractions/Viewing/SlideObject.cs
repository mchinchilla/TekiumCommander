namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>Something the viewer does not draw (a chart, an embedded object, a video): the app shows a labelled box.</summary>
/// <param name="Kind">What it is, for the label.</param>
public readonly record struct SlideObject(SlideObjectKind Kind);

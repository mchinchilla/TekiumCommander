namespace Tekium.Commander.Plugin.PptxViewer;

/// <summary>What text on a slide is read against: its colours, the colour the shape's style gives text, and where it is.</summary>
/// <param name="Colors">The slide's colours.</param>
/// <param name="DefaultColor">The colour of text that names none (the shape's <c>fontRef</c>); null for the scheme's text colour.</param>
/// <param name="Part">The part the text is in, for its links.</param>
/// <param name="SlideNumber">The slide's number, for slide number fields.</param>
internal sealed record TextContext(ColorContext Colors, uint? DefaultColor, string Part, int SlideNumber);

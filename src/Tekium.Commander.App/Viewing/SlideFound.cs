using Tekium.Commander.Abstractions.Viewing;

namespace Tekium.Commander.App.Viewing;

/// <summary>A match in a presentation (docs/adr/0061).</summary>
/// <param name="Slide">The slide, from 0.</param>
/// <param name="Text">The text box or table cell it is in; null when it is in the slide's notes.</param>
/// <param name="Paragraph">Which paragraph of that text, or of the notes, from 0.</param>
/// <param name="Start">Where in the paragraph's text, all its runs one after the other.</param>
/// <param name="Length">How many characters.</param>
internal readonly record struct SlideFound(int Slide, SlideText? Text, int Paragraph, int Start, int Length);

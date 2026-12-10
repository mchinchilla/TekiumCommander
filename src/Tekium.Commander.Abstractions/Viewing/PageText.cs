namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>A page's text in reading order, as the document holds it.</summary>
/// <param name="Text">The text, with line breaks between its lines.</param>
/// <param name="Boxes">
/// Where each UTF-16 unit of <paramref name="Text"/> is drawn, one box per unit: in points from the page's top left
/// corner as <see cref="IPageDocument.RenderAsync"/> draws it. An empty box for a character the page does not draw (a
/// line break the document added).
/// </param>
public sealed record PageText(string Text, ReadOnlyMemory<PageTextBox> Boxes);

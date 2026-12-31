using Avalonia;
using Tekium.Commander.Abstractions.Viewing;

namespace Tekium.Commander.App.Views;

/// <summary>A text as a <see cref="SlideDrawing"/> drew it: what a mark is drawn over, and a point looked for in.</summary>
/// <param name="Text">The text box's or table cell's text.</param>
/// <param name="Layout">It, laid out.</param>
/// <param name="ToSlide">From its box, whose top left corner is the origin, to the slide: moved and turned.</param>
internal readonly record struct PlacedText(SlideText Text, SlideTextLayout Layout, Matrix ToSlide);

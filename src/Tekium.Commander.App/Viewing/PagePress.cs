namespace Tekium.Commander.App.Viewing;

/// <summary>A press of the mouse on the pages, kept until the text of its page is read.</summary>
/// <param name="At">Where.</param>
/// <param name="Clicks">One starts a selection, two take the word, three the line.</param>
/// <param name="Extends">With Shift: it takes the selection there is up to here.</param>
internal readonly record struct PagePress(PagePoint At, int Clicks, bool Extends);

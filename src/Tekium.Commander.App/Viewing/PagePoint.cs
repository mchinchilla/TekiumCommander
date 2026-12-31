namespace Tekium.Commander.App.Viewing;

/// <summary>A point on a page, whatever the zoom and the scroll: it still says the same place once the page's text is read.</summary>
/// <param name="Page">The page, from 0.</param>
/// <param name="X">In points from its left edge; outside the page beside it.</param>
/// <param name="Y">In points from its top edge; outside the page above or below it.</param>
internal readonly record struct PagePoint(int Page, float X, float Y);

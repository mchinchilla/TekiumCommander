using Tekium.Commander.Abstractions.Viewing;

namespace Tekium.Commander.App.Viewing;

/// <summary>A match on a page of a paged document (docs/adr/0061).</summary>
/// <param name="Page">The page, from 0.</param>
/// <param name="Start">Where in the page's text.</param>
/// <param name="Length">How many characters.</param>
/// <param name="Boxes">What to mark: one rectangle per line it covers, in points from the page's top left corner.</param>
internal readonly record struct PageFound(int Page, int Start, int Length, PageTextBox[] Boxes);

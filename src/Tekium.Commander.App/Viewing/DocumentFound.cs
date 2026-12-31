using Tekium.Commander.Core.Viewing;

namespace Tekium.Commander.App.Viewing;

/// <summary>A match in a formatted document (docs/adr/0061).</summary>
/// <param name="ItemIndex">The row of the document's view it is in.</param>
/// <param name="Item">That row.</param>
/// <param name="Paragraph">Which paragraph of the row, from 0, in the order they are drawn.</param>
/// <param name="Start">Where in the paragraph's text, all its runs one after the other.</param>
/// <param name="Length">How many characters.</param>
internal readonly record struct DocumentFound(int ItemIndex, DocumentItem Item, int Paragraph, int Start, int Length);

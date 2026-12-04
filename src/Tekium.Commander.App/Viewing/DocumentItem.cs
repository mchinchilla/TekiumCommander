using Tekium.Commander.Abstractions.Viewing;

namespace Tekium.Commander.App.Viewing;

/// <summary>
/// One row of the document's view: a block, or a stretch of a long table's rows, so a table of a thousand rows is
/// built as it scrolls into view like any other block (docs/adr/0038 §4).
/// </summary>
/// <param name="Block">The block.</param>
/// <param name="FirstRow">For a table, the first row shown here.</param>
/// <param name="RowCount">For a table, how many rows are shown here.</param>
internal sealed record DocumentItem(DocumentBlock Block, int FirstRow, int RowCount);

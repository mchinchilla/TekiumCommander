using Tekium.Commander.Abstractions.Viewing;

namespace Tekium.Commander.Core.Viewing;

/// <summary>
/// One row of the document's view: a block, or a stretch of a long table's rows, so a table of a thousand rows is
/// built as it scrolls into view like any other block (docs/adr/0038 §4).
/// </summary>
/// <param name="Block">The block.</param>
/// <param name="FirstRow">For a table, the first row shown here.</param>
/// <param name="RowCount">For a table, how many rows are shown here.</param>
internal sealed record DocumentItem(DocumentBlock Block, int FirstRow, int RowCount)
{
    /// <summary>Which row of the view it is, from 0.</summary>
    public int Index { get; init; }

    /// <summary>
    /// Its paragraphs in the order the view draws them, table cells and nested tables included: what a search reads and
    /// how a match names its paragraph (docs/adr/0061). A cell past the table's columns is not drawn, and not listed.
    /// </summary>
    public void CollectParagraphs(List<DocumentParagraph> into) => Collect(Block, FirstRow, RowCount, into);

    /// <summary>How many grid columns <paramref name="table"/> takes: its own, or more when a row spans more.</summary>
    public static int ColumnsOf(DocumentTable table)
    {
        int columns = table.ColumnWidths.Count;
        foreach (DocumentTableRow row in table.Rows)
        {
            int spans = 0;
            foreach (DocumentTableCell cell in row.Cells)
            {
                spans += Math.Max(1, cell.ColumnSpan);
            }

            columns = Math.Max(columns, spans);
        }

        return columns;
    }

    /// <summary>All the text of <paramref name="paragraph"/>: its runs, one after the other.</summary>
    public static string TextOf(DocumentParagraph paragraph)
    {
        if (paragraph.Runs.Count == 1)
        {
            return paragraph.Runs[0].Text;
        }

        var text = new System.Text.StringBuilder();
        foreach (DocumentRun run in paragraph.Runs)
        {
            text.Append(run.Text);
        }

        return text.ToString();
    }

    /// <summary>The paragraphs of a cell, as <see cref="CollectParagraphs"/> lists them.</summary>
    public static void CollectCellParagraphs(DocumentTableCell cell, List<DocumentParagraph> into)
    {
        foreach (DocumentBlock inner in cell.Blocks)
        {
            Collect(inner, 0, inner.Value is DocumentTable nested ? nested.Rows.Count : 0, into);
        }
    }

    private static void Collect(DocumentBlock block, int firstRow, int rowCount, List<DocumentParagraph> into)
    {
        switch (block)
        {
            case DocumentParagraph paragraph:
                into.Add(paragraph);
                break;
            case DocumentTable table:
                int columns = ColumnsOf(table);
                int last = Math.Min(table.Rows.Count, firstRow + rowCount);
                for (int r = firstRow; r < last; r++)
                {
                    int column = 0;
                    foreach (DocumentTableCell cell in table.Rows[r].Cells)
                    {
                        if (column >= columns)
                        {
                            break;
                        }

                        CollectCellParagraphs(cell, into);
                        column += Math.Min(Math.Max(1, cell.ColumnSpan), columns - column);
                    }
                }

                break;
            case DocumentImage:
                break;
        }
    }
}

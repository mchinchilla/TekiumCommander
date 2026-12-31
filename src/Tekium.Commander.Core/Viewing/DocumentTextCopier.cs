using System.Text;
using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.Core.Sheets;

namespace Tekium.Commander.Core.Viewing;

/// <summary>
/// The text a selection takes of a formatted document (docs/adr/0068): a line per paragraph, list markers included, and a
/// table's cells separated by tabs, so a spreadsheet takes them apart. Pictures leave nothing.
/// </summary>
internal static class DocumentTextCopier
{
    /// <returns>The text; null when it is longer than <paramref name="maxChars"/>.</returns>
    public static string? Copy(IReadOnlyList<DocumentItem> items, DocumentSelection selection, string lineBreak, int maxChars)
    {
        var text = new StringBuilder();
        bool any = false;
        var paragraphs = new List<DocumentParagraph>();
        for (int i = selection.Start.Item; i < items.Count && i <= selection.End.Item; i++)
        {
            DocumentItem item = items[i];
            if (item.Block.Value is DocumentTable table && DocumentItem.ColumnsOf(table) > 1)
            {
                AppendTable(text, ref any, table, item, selection, lineBreak, maxChars, paragraphs);
            }
            else
            {
                // A paragraph, or a table of one column: a frame around a block of code or a quote, whose text is copied as it is.
                paragraphs.Clear();
                item.CollectParagraphs(paragraphs);
                AppendLines(text, ref any, paragraphs, i, 0, selection, lineBreak);
            }

            if (text.Length > maxChars)
            {
                return null;
            }
        }

        return text.ToString();
    }

    private static void AppendTable(StringBuilder text, ref bool any, DocumentTable table, DocumentItem item, DocumentSelection selection, string lineBreak, int maxChars, List<DocumentParagraph> paragraphs)
    {
        int columns = DocumentItem.ColumnsOf(table);
        int number = 0;
        int last = Math.Min(table.Rows.Count, item.FirstRow + item.RowCount);
        for (int r = item.FirstRow; r < last && text.Length <= maxChars; r++)
        {
            paragraphs.Clear();
            foreach (DocumentTableCell cell in table.Rows[r].Cells)
            {
                DocumentItem.CollectCellParagraphs(cell, paragraphs);
            }

            bool onlyRow = IsWithin(selection, item.Index, number, paragraphs.Count);
            var row = new TabbedText(lineBreak, maxChars);
            row.StartRow();
            int blanks = 0;       // columns passed since the last cell taken: written only if another follows
            bool taken = false;
            int column = 0;
            foreach (DocumentTableCell cell in table.Rows[r].Cells)
            {
                if (column >= columns)
                {
                    break;
                }

                paragraphs.Clear();
                DocumentItem.CollectCellParagraphs(cell, paragraphs);
                if (IsWithin(selection, item.Index, number, paragraphs.Count))
                {
                    AppendLines(text, ref any, paragraphs, item.Index, number, selection, lineBreak);
                    return;   // one cell or less: plain text
                }

                int span = Math.Min(Math.Max(1, cell.ColumnSpan), columns - column);
                if (Reaches(selection, item.Index, number, paragraphs))
                {
                    // Blank cells before the first one taken keep the columns lined up, when there are other rows.
                    for (; blanks > 0 && (taken || !onlyRow); blanks--)
                    {
                        row.Add(string.Empty);
                    }

                    var inside = new StringBuilder();
                    bool anyInside = false;
                    AppendLines(inside, ref anyInside, paragraphs, item.Index, number, selection, lineBreak);
                    row.Add(inside.ToString());
                    taken = true;
                    blanks = span - 1;
                }
                else
                {
                    blanks += span;
                }

                number += paragraphs.Count;
                column += span;
            }

            if (taken)
            {
                StartLine(text, ref any, lineBreak);
                text.Append(row);
            }
        }
    }

    /// <summary>Whether the selection stays within these paragraphs: a cell's or a row's.</summary>
    private static bool IsWithin(DocumentSelection selection, int item, int first, int count) =>
        selection.Start >= new DocumentPlace(item, first, 0) && selection.End < new DocumentPlace(item, first + count, 0);

    private static bool Reaches(DocumentSelection selection, int item, int first, List<DocumentParagraph> paragraphs) =>
        paragraphs.Count > 0
        && selection.End >= new DocumentPlace(item, first, 0)
        && selection.Start <= new DocumentPlace(item, first + paragraphs.Count - 1, int.MaxValue);

    /// <summary>A line per paragraph reached. <paramref name="first"/> is the number of the first one in its row of the view.</summary>
    private static void AppendLines(StringBuilder text, ref bool any, List<DocumentParagraph> paragraphs, int item, int first, DocumentSelection selection, string lineBreak)
    {
        for (int p = 0; p < paragraphs.Count; p++)
        {
            string whole = DocumentItem.TextOf(paragraphs[p]);
            if (!selection.TryRange(item, first + p, whole.Length, out int start, out int end))
            {
                continue;
            }

            StartLine(text, ref any, lineBreak);
            bool endsHere = selection.End.Item == item && selection.End.Paragraph == first + p;
            if (paragraphs[p].ListMarker is { Length: > 0 } marker && selection.SpansParagraphs && start == 0 && (end > 0 || !endsHere))
            {
                text.Append(marker).Append(' ');
            }

            text.Append(whole, start, end - start).Replace("\n", lineBreak, text.Length - (end - start), end - start);
        }
    }

    private static void StartLine(StringBuilder text, ref bool any, string lineBreak)
    {
        if (any)
        {
            text.Append(lineBreak);
        }

        any = true;
    }
}

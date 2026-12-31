using Tekium.Commander.Abstractions.Viewing;

namespace Tekium.Commander.Core.Viewing;

/// <summary>
/// The text of a presentation's slides as the rows a selection goes over (docs/adr/0068): one per text box or table that
/// has any, slide by slide, in the order the file lists them. Notes are not in it. A place in one is a
/// <see cref="DocumentPlace"/>, and <see cref="DocumentTextCopier"/> copies them as it does a document's.
/// </summary>
internal sealed class SlideTexts
{
    private readonly List<DocumentItem> _items = [];

    /// <summary>For each slide, where each of its texts is. By reference: two boxes that say the same are equal records.</summary>
    private readonly Dictionary<SlideText, (int Item, int Paragraph)>[] _places;

    /// <summary>For each slide, how many rows there are up to its end.</summary>
    private readonly int[] _ends;

    public SlideTexts(IReadOnlyList<Slide> slides)
    {
        ArgumentNullException.ThrowIfNull(slides);
        _places = new Dictionary<SlideText, (int, int)>[slides.Count];
        _ends = new int[slides.Count];
        for (int s = 0; s < slides.Count; s++)
        {
            var places = new Dictionary<SlideText, (int, int)>(ReferenceEqualityComparer.Instance);
            foreach (SlideElement element in slides[s].Elements)
            {
                switch (element.Content?.Value)
                {
                    case SlideText text when HasText(text):
                        places.TryAdd(text, (_items.Count, 0));
                        // A table of one cell, which is copied as plain lines.
                        Add(new DocumentTable([], [new DocumentTableRow([Cell(text, 1)])]));
                        break;
                    case SlideTable table when HasText(table):
                        Add(Table(table, places));
                        break;
                    case SlideText:
                    case SlideTable:
                    case SlideObject:
                    case null:
                        break;
                }
            }

            _places[s] = places;
            _ends[s] = _items.Count;
        }
    }

    /// <summary>The rows, in order.</summary>
    public IReadOnlyList<DocumentItem> Items => _items;

    /// <summary>Which row a text box or a table's cell of a slide is in, and the number of its first paragraph there.</summary>
    /// <returns>False when it has no text to select.</returns>
    public bool TryFind(int slide, SlideText text, out int item, out int paragraph)
    {
        bool found = _places[slide].TryGetValue(text, out (int Item, int Paragraph) place);
        (item, paragraph) = place;
        return found;
    }

    /// <summary>The end of a slide's text; on one without any, of the text before it, or the presentation's start.</summary>
    public DocumentPlace EndOf(int slide)
    {
        if (_ends[slide] == 0)
        {
            return default;
        }

        DocumentItem last = _items[_ends[slide] - 1];
        var paragraphs = new List<DocumentParagraph>();
        last.CollectParagraphs(paragraphs);
        return new DocumentPlace(last.Index, paragraphs.Count - 1, DocumentItem.TextOf(paragraphs[^1]).Length);
    }

    private void Add(DocumentTable table) => _items.Add(new DocumentItem(table, 0, table.Rows.Count) { Index = _items.Count });

    /// <summary>The table with a blank cell wherever a merge covers columns: the file's rows leave those cells out.</summary>
    private DocumentTable Table(SlideTable table, Dictionary<SlideText, (int, int)> places)
    {
        var rows = new List<DocumentTableRow>(table.Rows.Count);
        int paragraph = 0;
        foreach (SlideTableRow row in table.Rows)
        {
            var cells = new List<DocumentTableCell>(row.Cells.Count);
            int column = 0;
            foreach (SlideTableCell cell in row.Cells)
            {
                if (cell.Column > column)
                {
                    cells.Add(new DocumentTableCell([], cell.Column - column));
                    column = cell.Column;
                }

                int span = Math.Max(1, cell.ColumnSpan);
                cells.Add(Cell(cell.Text, span));
                places.TryAdd(cell.Text, (_items.Count, paragraph));
                paragraph += cell.Text.Paragraphs.Count;
                column += span;
            }

            rows.Add(new DocumentTableRow(cells));
        }

        return new DocumentTable(table.ColumnWidths, rows);
    }

    private static DocumentTableCell Cell(SlideText text, int span)
    {
        var blocks = new DocumentBlock[text.Paragraphs.Count];
        for (int i = 0; i < blocks.Length; i++)
        {
            blocks[i] = text.Paragraphs[i];
        }

        return new DocumentTableCell(blocks, span);
    }

    private static bool HasText(SlideTable table)
    {
        foreach (SlideTableRow row in table.Rows)
        {
            foreach (SlideTableCell cell in row.Cells)
            {
                if (HasText(cell.Text))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool HasText(SlideText text)
    {
        foreach (DocumentParagraph paragraph in text.Paragraphs)
        {
            foreach (DocumentRun run in paragraph.Runs)
            {
                if (run.Text.Length > 0)
                {
                    return true;
                }
            }
        }

        return false;
    }
}

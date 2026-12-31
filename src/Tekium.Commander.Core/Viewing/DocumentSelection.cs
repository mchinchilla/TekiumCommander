namespace Tekium.Commander.Core.Viewing;

/// <summary>What is selected in a formatted document (docs/adr/0068).</summary>
/// <param name="Anchor">Where it began: Shift+click and dragging leave it there.</param>
/// <param name="Caret">Where it was taken to, before or after the anchor.</param>
internal readonly record struct DocumentSelection(DocumentPlace Anchor, DocumentPlace Caret)
{
    public DocumentPlace Start => Anchor <= Caret ? Anchor : Caret;

    public DocumentPlace End => Anchor <= Caret ? Caret : Anchor;

    public bool IsEmpty => Anchor == Caret;

    /// <summary>Whether it goes from one paragraph to another.</summary>
    public bool SpansParagraphs => Anchor.Item != Caret.Item || Anchor.Paragraph != Caret.Paragraph;

    /// <summary>
    /// What it takes of a paragraph <paramref name="length"/> characters long. False when it does not reach it; true and
    /// nothing taken when it only passes its start or its end, or it is empty.
    /// </summary>
    public bool TryRange(int item, int paragraph, int length, out int start, out int end)
    {
        var first = new DocumentPlace(item, paragraph, 0);
        DocumentPlace from = Start;
        DocumentPlace to = End;
        start = 0;
        end = 0;
        if (to < first || from > first with { Index = int.MaxValue })
        {
            return false;
        }

        start = from > first ? Math.Min(from.Index, length) : 0;
        end = to < first with { Index = length } ? to.Index : length;
        return true;
    }
}

using Tekium.Commander.Core.Search;

namespace Tekium.Commander.App.Viewing;

/// <summary>What is selected in a document of pages (docs/adr/0068).</summary>
/// <param name="Anchor">Where it began: Shift+click and dragging leave it there.</param>
/// <param name="Caret">Where it was taken to, before or after the anchor. An index past the page's text is its end.</param>
internal readonly record struct PageSelection(PagePlace Anchor, PagePlace Caret)
{
    public PagePlace Start => IsForward ? Anchor : Caret;

    public PagePlace End => IsForward ? Caret : Anchor;

    public bool IsEmpty => Anchor == Caret;

    private bool IsForward => Anchor.Page < Caret.Page || (Anchor.Page == Caret.Page && Anchor.Index <= Caret.Index);
}

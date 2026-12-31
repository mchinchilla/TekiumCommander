using Tekium.Commander.Core.Search;

namespace Tekium.Commander.App.Viewing;

/// <summary>What is selected in the text viewer (docs/adr/0068), by lines and by columns as shown, tabs expanded.</summary>
/// <param name="Anchor">Where it began: Shift+click and dragging leave it there.</param>
/// <param name="Caret">Where it was taken to, before or after the anchor. A column past the line is its end.</param>
internal readonly record struct TextSelection(TextPosition Anchor, TextPosition Caret)
{
    public TextPosition Start => IsForward ? Anchor : Caret;

    public TextPosition End => IsForward ? Caret : Anchor;

    public bool IsEmpty => Anchor == Caret;

    private bool IsForward => Anchor.Line < Caret.Line || (Anchor.Line == Caret.Line && Anchor.Column <= Caret.Column);
}

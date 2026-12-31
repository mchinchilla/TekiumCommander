using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace Tekium.Commander.App.Views;

/// <summary>
/// A paragraph's text in a formatted document. The selection goes across paragraphs (docs/adr/0068), so the window
/// follows the mouse and this only draws its part and says which character is at a point. Its inlines hold the
/// paragraph's text one for one: a place in one is the same place in the other.
/// </summary>
internal sealed class DocumentTextBlock : TextBlock
{
    private static readonly Cursor OverText = new(StandardCursorType.Ibeam);

    private int _start;
    private int _end;

    public DocumentTextBlock() => Cursor = OverText;

    /// <summary>Which paragraph of its row of the view it is.</summary>
    public required int Number { get; init; }

    /// <summary>The paragraph's text.</summary>
    public required string Whole { get; init; }

    /// <summary>What is drawn as selected, from its first character to past its last.</summary>
    internal (int Start, int End) Selected => (_start, _end);

    public void ShowSelected(int start, int end)
    {
        if (_start != start || _end != end)
        {
            _start = start;
            _end = end;
            InvalidateVisual();
        }
    }

    /// <summary>The place between two characters nearest to a point of this control, and the character at it.</summary>
    public int CaretAt(Point point, out int character)
    {
        CharacterHit hit = TextLayout.HitTestPoint(point).CharacterHit;
        character = Math.Clamp(hit.FirstCharacterIndex, 0, Math.Max(0, Whole.Length - 1));
        int caret = Math.Clamp(hit.FirstCharacterIndex + hit.TrailingLength, 0, Whole.Length);
        // Past the end of a line broken inside the paragraph: before the break, not at the start of the next line.
        return hit.TrailingLength > 0 && caret > 0 && Whole[caret - 1] == '\n' ? caret - 1 : caret;
    }

    /// <summary>Where a character is drawn, just inside the side it starts on and halfway down: what tests click on.</summary>
    internal Point PointOf(int index)
    {
        Rect box = TextLayout.HitTestTextPosition(index);
        return new Point(box.X + 1, box.Center.Y);
    }

    protected override void RenderTextLayout(DrawingContext context, Point origin)
    {
        if (_end > _start && Application.Current?.TryGetResource("TcPageSelectionBrush", null, out object? found) == true && found is IBrush brush)
        {
            foreach (Rect part in TextLayout.HitTestTextRange(_start, _end - _start))
            {
                context.FillRectangle(brush, part.Translate(origin));
            }
        }

        base.RenderTextLayout(context, origin);
    }
}

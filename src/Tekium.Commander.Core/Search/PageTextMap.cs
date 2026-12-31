using Tekium.Commander.Abstractions.Viewing;

namespace Tekium.Commander.Core.Search;

/// <summary>
/// A page's text by where it is drawn (docs/adr/0068): the place in the text nearest to a point, and the rectangles
/// that mark a range. The lines are found once: a character's box is only as high as its ink, so a point is looked for
/// by lines first, then by characters.
/// </summary>
internal sealed class PageTextMap
{
    /// <summary>How far a line reaches above and below its ink, by its height: the space between two lines is theirs.</summary>
    private const float Reach = 0.2f;

    /// <summary>A point beside a line belongs to it before to one above or below: how much farther those count.</summary>
    private const float DownWeight = 20;

    private readonly string _text;
    private readonly ReadOnlyMemory<PageTextBox> _boxes;
    private readonly List<PageTextLine> _lines = [];

    public PageTextMap(PageText page)
    {
        _text = page.Text;
        _boxes = page.Boxes;
        ReadOnlySpan<PageTextBox> boxes = _boxes.Span;
        int count = Math.Min(_text.Length, boxes.Length);
        PageTextLine? open = null;
        for (int i = 0; i < count; i++)
        {
            PageTextBox box = boxes[i];
            if (box.IsEmpty)
            {
                continue;
            }

            if (open is { } line && (TextLineBoxes.SameLine(line.Box, box) || IsNextTo(line, i, box)))
            {
                open = new PageTextLine(line.Start, i + 1, TextLineBoxes.Union(line.Box, box));
                continue;
            }

            if (open is { } done)
            {
                _lines.Add(done);
            }

            open = new PageTextLine(i, i + 1, box);
        }

        if (open is { } last)
        {
            _lines.Add(last);
        }
    }

    /// <summary>The place between two characters nearest to a point, in points from the page's top left corner.</summary>
    public int CaretAt(float x, float y)
    {
        int unit = UnitAt(x, y);
        if (unit < 0)
        {
            return 0;
        }

        PageTextBox box = _boxes.Span[unit];
        bool right = x > (box.Left + box.Right) / 2;
        int after = unit + (char.IsHighSurrogate(_text[unit]) && unit + 1 < _text.Length ? 2 : 1);
        return right != IsRightToLeft(_text[unit]) ? after : unit;
    }

    /// <summary>Whether a point is on a line of text: the pointer says it can be selected.</summary>
    public bool IsOverText(float x, float y)
    {
        foreach (PageTextLine line in _lines)
        {
            if (Down(line.Box, y) == 0 && Across(line.Box, x) == 0)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The word, the blank or the punctuation nearest to a point: what a double click takes.</summary>
    public TextMatch WordAt(float x, float y)
    {
        int unit = UnitAt(x, y);
        return unit < 0 ? default : TextWords.At(_text, unit);
    }

    /// <summary>The line nearest to a point: what three clicks take.</summary>
    public TextMatch LineAt(float x, float y) =>
        NearestLine(x, y) is { } line ? new TextMatch(line.Start, line.End - line.Start) : default;

    /// <summary>What marks the text from <paramref name="start"/> up to <paramref name="end"/>: one box per line, as high as the line.</summary>
    public PageTextBox[] BoxesOf(int start, int end)
    {
        var marks = new List<PageTextBox>();
        ReadOnlySpan<PageTextBox> boxes = _boxes.Span;
        foreach (PageTextLine line in _lines)
        {
            float left = float.MaxValue;
            float right = float.MinValue;
            for (int i = Math.Max(start, line.Start); i < Math.Min(end, line.End); i++)
            {
                if (!boxes[i].IsEmpty)
                {
                    left = Math.Min(left, boxes[i].Left);
                    right = Math.Max(right, boxes[i].Right);
                }
            }

            if (right > left)
            {
                marks.Add(new PageTextBox(left, line.Box.Top, right, line.Box.Bottom));
            }
        }

        return [.. marks];
    }

    /// <summary>
    /// Whether a character carries on a line although their inks hardly share a height: a comma hangs below it, a quote
    /// or a superscript sits at its top. It must come right beside it, with no line break between.
    /// </summary>
    private bool IsNextTo(PageTextLine line, int index, PageTextBox box)
    {
        PageTextBox whole = line.Box;
        float height = Math.Max(whole.Bottom - whole.Top, box.Bottom - box.Top);
        float slack = height / 2;
        bool fits = (box.Top >= whole.Top - slack && box.Bottom <= whole.Bottom + slack)
            || (whole.Top >= box.Top - slack && whole.Bottom <= box.Bottom + slack);
        bool after = box.Left >= whole.Right - slack && box.Left <= whole.Right + (3 * height);
        bool before = box.Right <= whole.Left + slack && box.Right >= whole.Left - (3 * height);   // right to left
        return fits && (after || before) && !_text.AsSpan(line.End, index - line.End).Contains('\n');
    }

    /// <summary>The character nearest to a point, on the line nearest to it; -1 with no text.</summary>
    private int UnitAt(float x, float y)
    {
        if (NearestLine(x, y) is not { } line)
        {
            return -1;
        }

        ReadOnlySpan<PageTextBox> boxes = _boxes.Span;
        int nearest = line.Start;
        float distance = float.MaxValue;
        for (int i = line.Start; i < line.End; i++)
        {
            if (!boxes[i].IsEmpty && Across(boxes[i], x) is var across && across < distance)
            {
                distance = across;
                nearest = i;
            }
        }

        return nearest;
    }

    private PageTextLine? NearestLine(float x, float y)
    {
        PageTextLine? nearest = null;
        float distance = float.MaxValue;
        foreach (PageTextLine line in _lines)
        {
            float away = Across(line.Box, x) + (DownWeight * Down(line.Box, y));
            if (away < distance)
            {
                distance = away;
                nearest = line;
            }
        }

        return nearest;
    }

    private static float Across(PageTextBox box, float x) => Math.Max(0, Math.Max(box.Left - x, x - box.Right));

    private static float Down(PageTextBox box, float y)
    {
        float reach = (box.Bottom - box.Top) * Reach;
        return Math.Max(0, Math.Max(box.Top - reach - y, y - box.Bottom - reach));
    }

    /// <summary>Hebrew, Arabic and the scripts beside them, with their presentation forms.</summary>
    private static bool IsRightToLeft(char c) => c is (>= '\u0590' and <= '\u08FF') or (>= '\uFB1D' and <= '\uFDFF') or (>= '\uFE70' and <= '\uFEFC');
}

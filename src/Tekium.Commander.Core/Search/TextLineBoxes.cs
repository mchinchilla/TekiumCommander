using Tekium.Commander.Abstractions.Viewing;

namespace Tekium.Commander.Core.Search;

/// <summary>
/// The characters of a match on a page as the rectangles that mark it (docs/adr/0061): the boxes of characters next to
/// each other on one line become one; a new line, or a jump sideways (another column), starts another.
/// </summary>
internal static class TextLineBoxes
{
    public static PageTextBox[] Merge(ReadOnlySpan<PageTextBox> characters)
    {
        var merged = new List<PageTextBox>(2);
        PageTextBox? open = null;
        foreach (PageTextBox box in characters)
        {
            if (box.IsEmpty)
            {
                continue;
            }

            if (open is { } line && SameLine(line, box))
            {
                open = Union(line, box);
                continue;
            }

            if (open is { } done)
            {
                merged.Add(done);
            }

            open = box;
        }

        if (open is { } last)
        {
            merged.Add(last);
        }

        return [.. merged];
    }

    /// <summary>What both cover together.</summary>
    internal static PageTextBox Union(PageTextBox one, PageTextBox other) =>
        new(Math.Min(one.Left, other.Left), Math.Min(one.Top, other.Top), Math.Max(one.Right, other.Right), Math.Max(one.Bottom, other.Bottom));

    /// <summary>
    /// Whether <paramref name="box"/> carries on <paramref name="line"/>: their heights overlap by half the smaller one, and
    /// it starts no further than a few characters' width past the line's end.
    /// </summary>
    internal static bool SameLine(PageTextBox line, PageTextBox box)
    {
        float overlap = Math.Min(line.Bottom, box.Bottom) - Math.Max(line.Top, box.Top);
        float height = Math.Min(line.Bottom - line.Top, box.Bottom - box.Top);
        return overlap >= height / 2 && box.Left <= line.Right + (3 * height) && box.Right >= line.Left;
    }
}

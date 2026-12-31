using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Tekium.Commander.App.Viewing;

namespace Tekium.Commander.App.Views;

/// <summary>A line of a text file as the views that draw only the lines on screen measure and mark it (docs/adr/0068).</summary>
internal static class LineText
{
    /// <summary>
    /// The column nearest to <paramref name="x"/>, from the line's start. Measured on the line as laid out, never by
    /// counting characters: wide and combining characters do not take one cell each.
    /// </summary>
    /// <param name="line">The line as shown.</param>
    /// <param name="typeface">Its font.</param>
    /// <param name="size">Its size.</param>
    /// <param name="x">In pixels from the line's start.</param>
    /// <param name="character">The character there.</param>
    public static int ColumnAt(string line, Typeface typeface, double size, double x, out int character)
    {
        character = 0;
        if (line.Length == 0)
        {
            return 0;
        }

        using var layout = new TextLayout(line, typeface, size, null);
        CharacterHit hit = layout.TextLines[0].GetCharacterHitFromDistance(Math.Max(0, x));
        character = Math.Min(hit.FirstCharacterIndex, line.Length - 1);
        return Math.Min(hit.FirstCharacterIndex + hit.TrailingLength, line.Length);
    }

    /// <summary>Where a column starts, in pixels from the line's start.</summary>
    public static double StartOf(FormattedText line, int column) =>
        column > 0 ? line.BuildHighlightGeometry(default, 0, column)?.Bounds.Right ?? 0 : 0;

    /// <summary>The selection's part on one line; past the line's end, a little more where its break is selected too.</summary>
    /// <param name="context">Where to draw.</param>
    /// <param name="brush">What marks it.</param>
    /// <param name="selected">The selection.</param>
    /// <param name="index">Which line this is.</param>
    /// <param name="length">Its length, as shown.</param>
    /// <param name="line">Its text laid out; null when it is empty.</param>
    /// <param name="origin">Where it is drawn.</param>
    /// <param name="height">How high a line is.</param>
    /// <param name="breakWidth">How wide a break is marked.</param>
    public static void DrawSelection(DrawingContext context, IBrush brush, TextSelection selected, int index, int length, FormattedText? line, Point origin, double height, double breakWidth)
    {
        if (selected.IsEmpty || index < selected.Start.Line || index > selected.End.Line)
        {
            return;
        }

        int start = index == selected.Start.Line ? Math.Min(selected.Start.Column, length) : 0;
        int end = index == selected.End.Line ? Math.Min(selected.End.Column, length) : length;
        if (end > start && line?.BuildHighlightGeometry(origin, start, end - start) is { } behind)
        {
            // As high as the line, not as its letters: the lines selected then make one block.
            Rect bounds = behind.Bounds;
            double scale = height / Math.Max(1, bounds.Height);
            using (context.PushTransform(Matrix.CreateScale(1, scale) * Matrix.CreateTranslation(0, origin.Y - (bounds.Y * scale))))
            {
                context.DrawGeometry(brush, null, behind);
            }
        }

        if (index < selected.End.Line)
        {
            context.FillRectangle(brush, new Rect(origin.X + (line?.WidthIncludingTrailingWhitespace ?? 0), origin.Y, breakWidth, height));
        }
    }
}

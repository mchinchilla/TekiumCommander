using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.Core.Viewing;

namespace Tekium.Commander.App.Views;

/// <summary>
/// A slide's text laid out in its box, in points (docs/adr/0040 §4): each paragraph wrapped to the box less its
/// insets and its indent, its bullet in the hanging indent, the whole anchored to the top, middle or bottom. Overflow is
/// not clipped: the app's font is not the deck's, and a box the program filled exactly may need a little more here.
/// </summary>
internal sealed class SlideTextLayout
{
    /// <summary>A line's height as a multiple of the text's size, at single spacing.</summary>
    private const double SingleLine = 1.2;

    /// <summary>Text whose size the file does not give, in points: presentation programs' default.</summary>
    private const double DefaultSize = 18;

    /// <summary>How wide a line that does not wrap may run, in points: ten slides' width.</summary>
    private const double UnwrappedWidth = 10_000;

    private readonly List<Line> _lines = [];
    private readonly SlideText _text;
    private readonly double _height;

    /// <param name="text">The text.</param>
    /// <param name="width">Its box's width, in points, insets included.</param>
    /// <param name="height">Its box's height.</param>
    /// <param name="mono">The face monospaced runs are set in.</param>
    public SlideTextLayout(SlideText text, double width, double height, FontFamily mono)
    {
        _text = text;
        _height = height;
        SlideInsets insets = text.Insets;
        double available = Math.Max(1, width - insets.Left - insets.Right);
        double y = 0;
        foreach (DocumentParagraph paragraph in text.Paragraphs)
        {
            y += paragraph.SpaceBefore ?? 0;
            double size = Size(paragraph);
            double indent = Math.Clamp(paragraph.Indent ?? 0, 0, available - 1);
            FormattedText body = Body(paragraph, size, mono, out bool empty);
            body.FlowDirection = paragraph.RightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            body.TextAlignment = paragraph.Alignment switch
            {
                ParagraphAlignment.Center => TextAlignment.Center,
                ParagraphAlignment.End => TextAlignment.End,
                ParagraphAlignment.Justify => TextAlignment.Justify,
                _ => TextAlignment.Start,
            };
            // Unwrapped text runs on past its box; aligned text needs the box's width to be aligned in.
            bool unbounded = !text.Wrap && body.TextAlignment == TextAlignment.Start && !paragraph.RightToLeft;
            body.MaxTextWidth = unbounded ? UnwrappedWidth : available - indent;
            if (paragraph.LineSpacing is double spacing && Math.Abs(spacing - 1) > 0.001 && spacing > 0)
            {
                body.LineHeight = size * SingleLine * spacing;
            }

            // An empty paragraph still takes a line.
            double lineHeight = double.IsNaN(body.LineHeight) || body.LineHeight <= 0 ? size * SingleLine : body.LineHeight;
            double bodyHeight = empty ? lineHeight : body.Height;
            double bodyX = paragraph.RightToLeft ? 0 : indent;

            FormattedText? marker = null;
            double markerX = 0;
            if (paragraph.ListMarker is { Length: > 0 } listMarker)
            {
                DocumentRun first = paragraph.Runs.Count > 0 ? paragraph.Runs[0] : new DocumentRun(string.Empty, RunStyle.None, size, null);
                marker = new FormattedText(listMarker, CultureInfo.CurrentCulture, body.FlowDirection, Typeface.Default, size, Brush(first.Color));
                double start = Math.Max(0, indent + paragraph.FirstLineIndent);
                markerX = paragraph.RightToLeft ? available - start - marker.WidthIncludingTrailingWhitespace : start;
            }

            _lines.Add(new Line(empty ? null : body, bodyX, y, marker, markerX));
            y += bodyHeight + (paragraph.SpaceAfter ?? 0);
        }

        Height = y;
    }

    /// <summary>The text's height, without the insets.</summary>
    public double Height { get; }

    /// <summary>Draws the text in its box, whose top left corner is the drawing's origin.</summary>
    public void Draw(DrawingContext context)
    {
        SlideInsets insets = _text.Insets;
        double room = _height - insets.Top - insets.Bottom;
        double top = insets.Top + _text.Anchor switch
        {
            SlideTextAnchor.Center => (room - Height) / 2,
            SlideTextAnchor.Bottom => room - Height,
            _ => 0,
        };

        double left = insets.Left;
        foreach (Line line in _lines)
        {
            if (line.Body is not null)
            {
                context.DrawText(line.Body, new Point(left + line.X, top + line.Y));
            }

            if (line.Marker is not null)
            {
                context.DrawText(line.Marker, new Point(left + line.MarkerX, top + line.Y));
            }
        }
    }

    /// <summary>
    /// Draws <paramref name="brush"/> behind characters <paramref name="start"/> to <paramref name="start"/> +
    /// <paramref name="length"/> of paragraph <paramref name="paragraph"/>, where <see cref="Draw"/> puts them
    /// (docs/adr/0061). Measured on the laid-out text, so wrapped lines and other scripts land where they are drawn.
    /// </summary>
    public void DrawMark(DrawingContext context, int paragraph, int start, int length, IBrush brush)
    {
        if (paragraph < 0 || paragraph >= _lines.Count || _lines[paragraph] is not { Body: { } body } line)
        {
            return;
        }

        SlideInsets insets = _text.Insets;
        double room = _height - insets.Top - insets.Bottom;
        double top = insets.Top + _text.Anchor switch
        {
            SlideTextAnchor.Center => (room - Height) / 2,
            SlideTextAnchor.Bottom => room - Height,
            _ => 0,
        };

        int count = Math.Min(length, DocumentItem.TextOf(_text.Paragraphs[paragraph]).Length - start);
        if (start >= 0 && count > 0 && body.BuildHighlightGeometry(new Point(insets.Left + line.X, top + line.Y), start, count) is { } mark)
        {
            context.DrawGeometry(brush, null, mark);
        }
    }

    private static double Size(DocumentParagraph paragraph)
    {
        double size = 0;
        foreach (DocumentRun run in paragraph.Runs)
        {
            size = Math.Max(size, run.Size);
        }

        return size > 0 ? size : DefaultSize;
    }

    private static FormattedText Body(DocumentParagraph paragraph, double size, FontFamily mono, out bool empty)
    {
        var text = new System.Text.StringBuilder();
        foreach (DocumentRun run in paragraph.Runs)
        {
            text.Append(run.Text);
        }

        empty = text.Length == 0;
        var body = new FormattedText(text.ToString(), CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default, size, Brush(null));
        int start = 0;
        foreach (DocumentRun run in paragraph.Runs)
        {
            int length = run.Text.Length;
            if (length == 0)
            {
                continue;
            }

            double runSize = run.Size > 0 ? run.Size : size;
            if ((run.Style & (RunStyle.Superscript | RunStyle.Subscript)) != 0)
            {
                runSize *= 0.65;
            }

            body.SetFontSize(runSize, start, length);
            body.SetForegroundBrush(Brush(run.Color), start, length);
            if ((run.Style & RunStyle.Bold) != 0)
            {
                body.SetFontWeight(FontWeight.Bold, start, length);
            }

            if ((run.Style & RunStyle.Italic) != 0)
            {
                body.SetFontStyle(FontStyle.Italic, start, length);
            }

            if ((run.Style & RunStyle.Monospace) != 0)
            {
                body.SetFontFamily(mono, start, length);
            }

            bool underline = (run.Style & RunStyle.Underline) != 0;
            bool strikethrough = (run.Style & RunStyle.Strikethrough) != 0;
            if (underline || strikethrough)
            {
                var decorations = new TextDecorationCollection();
                if (underline)
                {
                    decorations.AddRange(TextDecorations.Underline);
                }

                if (strikethrough)
                {
                    decorations.AddRange(TextDecorations.Strikethrough);
                }

                body.SetTextDecorations(decorations, start, length);
            }

            start += length;
        }

        return body;
    }

    private static SolidColorBrush Brush(uint? rgb) =>
        new(rgb is uint color ? Color.FromRgb((byte)(color >> 16), (byte)(color >> 8), (byte)color) : Colors.Black);

    /// <summary>A paragraph's text (null when it has none) and its marker, placed in the box.</summary>
    private sealed record Line(FormattedText? Body, double X, double Y, FormattedText? Marker, double MarkerX);
}

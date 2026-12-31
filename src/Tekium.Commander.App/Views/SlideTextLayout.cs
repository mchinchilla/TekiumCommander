using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Utilities;
using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.Core.Viewing;

namespace Tekium.Commander.App.Views;

/// <summary>
/// A slide's text laid out in its box, in points (docs/adr/0040 §4): each paragraph wrapped to the box less its
/// insets and its indent, its bullet in the hanging indent, the whole anchored to the top, middle or bottom. Overflow is
/// not clipped: the app's font is not the deck's, and a box the program filled exactly may need a little more here.
/// </summary>
internal sealed class SlideTextLayout : IDisposable
{
    /// <summary>A line's height as a multiple of the text's size, at single spacing.</summary>
    private const double SingleLine = 1.2;

    /// <summary>Text whose size the file does not give, in points: presentation programs' default.</summary>
    private const double DefaultSize = 18;

    /// <summary>How wide a line that does not wrap may run, in points: ten slides' width.</summary>
    private const double UnwrappedWidth = 10_000;

    private readonly List<Line> _lines = [];
    private readonly SlideText _text;
    private readonly FontFamily _mono;

    /// <summary>Each paragraph asked about, laid out to be measured; empty until one is.</summary>
    private TextLayout?[] _measured = [];

    /// <param name="text">The text.</param>
    /// <param name="width">Its box's width, in points, insets included.</param>
    /// <param name="height">Its box's height.</param>
    /// <param name="mono">The face monospaced runs are set in.</param>
    public SlideTextLayout(SlideText text, double width, double height, FontFamily mono)
    {
        _text = text;
        _mono = mono;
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

            _lines.Add(new Line(empty ? null : body, size, bodyX, y, bodyHeight, marker, markerX));
            y += bodyHeight + (paragraph.SpaceAfter ?? 0);
        }

        Height = y;
        Box = new Rect(0, 0, width, height);
        double room = height - insets.Top - insets.Bottom;
        double top = insets.Top + text.Anchor switch
        {
            SlideTextAnchor.Center => (room - Height) / 2,
            SlideTextAnchor.Bottom => room - Height,
            _ => 0,
        };
        Area = new Rect(insets.Left, top, available, Height);
    }

    /// <summary>The box, insets included.</summary>
    public Rect Box { get; }

    /// <summary>Where the text goes in the box, as wide as its lines may be; past the box when it does not fit.</summary>
    public Rect Area { get; }

    /// <summary>The text's height, without the insets.</summary>
    public double Height { get; }

    /// <summary>Draws the text in its box, whose top left corner is the drawing's origin.</summary>
    public void Draw(DrawingContext context)
    {
        (double left, double top) = Area.Position;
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
    /// Draws <paramref name="brush"/> over characters <paramref name="start"/> to <paramref name="start"/> +
    /// <paramref name="length"/> of paragraph <paramref name="paragraph"/>, where <see cref="Draw"/> puts them
    /// (docs/adr/0061, 0068). Measured on the laid-out text, so wrapped lines and other scripts land where they are drawn.
    /// </summary>
    public void DrawMark(DrawingContext context, int paragraph, int start, int length, IBrush brush)
    {
        if (paragraph < 0 || paragraph >= _lines.Count || _lines[paragraph].Body is null)
        {
            return;
        }

        int count = Math.Min(length, DocumentItem.TextOf(_text.Paragraphs[paragraph]).Length - start);
        if (start >= 0 && count > 0)
        {
            foreach (Rect part in Measured(paragraph).HitTestTextRange(start, count))
            {
                context.FillRectangle(brush, part.Translate(Origin(paragraph)));
            }
        }
    }

    /// <summary>Where a character is drawn in the box, as <see cref="DrawMark"/> marks it; for tests.</summary>
    internal Rect BoundsOf(int paragraph, int index) => _lines[paragraph].Body is null
        ? new Rect(default(Point) + Origin(paragraph), new Size(0, _lines[paragraph].Height))
        : Measured(paragraph).HitTestTextRange(index, 1).First().Translate(Origin(paragraph));

    public void Dispose()
    {
        foreach (TextLayout? measured in _measured)
        {
            measured?.Dispose();
        }

        _measured = [];
    }

    /// <summary>From the box's corner to a paragraph's text.</summary>
    private Vector Origin(int paragraph) => new(Area.X + _lines[paragraph].X, Area.Y + _lines[paragraph].Y);

    /// <summary>
    /// A paragraph as <see cref="Draw"/> lays it out, to ask what is where; made when first asked. FormattedText, which
    /// draws, does not say what is at a point, and gives right-to-left text mirrored. It does not justify either, so
    /// neither does this. A test holds the two together by the pixels drawn.
    /// </summary>
    private TextLayout Measured(int paragraph)
    {
        if (_measured.Length == 0)
        {
            _measured = new TextLayout?[_lines.Count];
        }

        if (_measured[paragraph] is { } made)
        {
            return made;
        }

        DocumentParagraph source = _text.Paragraphs[paragraph];
        Line line = _lines[paragraph];
        FormattedText body = line.Body!;
        var measured = new TextLayout(
            DocumentItem.TextOf(source),
            Typeface.Default,
            line.Size,
            Brushes.Black,
            textAlignment: body.TextAlignment == TextAlignment.Justify ? TextAlignment.Start : body.TextAlignment,
            textWrapping: TextWrapping.Wrap,
            flowDirection: body.FlowDirection,
            maxWidth: body.MaxTextWidth,
            lineHeight: body.LineHeight,
            textStyleOverrides: Styles(source, line.Size, _mono));
        _measured[paragraph] = measured;
        return measured;
    }

    /// <summary>The place between two characters nearest to a point of the box (docs/adr/0068), and the character at it.</summary>
    /// <param name="point">The point.</param>
    /// <param name="paragraph">The paragraph at its height, or the closest one.</param>
    /// <param name="character">The character there; 0 in an empty paragraph.</param>
    public int CaretAt(Point point, out int paragraph, out int character)
    {
        paragraph = 0;
        character = 0;
        double nearest = double.MaxValue;
        for (int i = 0; i < _lines.Count; i++)
        {
            double away = DocumentBlockView.Away(Area.Y + _lines[i].Y, Area.Y + _lines[i].Y + _lines[i].Height, point.Y);
            if (away < nearest)
            {
                nearest = away;
                paragraph = i;
            }
        }

        if (_lines.Count == 0 || _lines[paragraph].Body is null)
        {
            return 0;
        }

        string text = DocumentItem.TextOf(_text.Paragraphs[paragraph]);
        CharacterHit hit = Measured(paragraph).HitTestPoint(point - Origin(paragraph)).CharacterHit;
        character = Math.Clamp(hit.FirstCharacterIndex, 0, text.Length - 1);
        int caret = Math.Clamp(hit.FirstCharacterIndex + hit.TrailingLength, 0, text.Length);
        // Past the end of a line broken inside the paragraph: before the break, not at the start of the next line.
        return hit.TrailingLength > 0 && caret > 0 && text[caret - 1] == '\n' ? caret - 1 : caret;
    }

    /// <summary>What each run's text measures by: the same face and size <see cref="Body"/> gives it.</summary>
    private static List<ValueSpan<TextRunProperties>> Styles(DocumentParagraph paragraph, double size, FontFamily mono)
    {
        var styles = new List<ValueSpan<TextRunProperties>>(paragraph.Runs.Count);
        int start = 0;
        foreach (DocumentRun run in paragraph.Runs)
        {
            if (run.Text.Length > 0)
            {
                var face = new Typeface(
                    (run.Style & RunStyle.Monospace) != 0 ? mono : Typeface.Default.FontFamily,
                    (run.Style & RunStyle.Italic) != 0 ? FontStyle.Italic : FontStyle.Normal,
                    (run.Style & RunStyle.Bold) != 0 ? FontWeight.Bold : FontWeight.Normal);
                styles.Add(new ValueSpan<TextRunProperties>(start, run.Text.Length, new GenericTextRunProperties(face, SizeOf(run, size))));
                start += run.Text.Length;
            }
        }

        return styles;
    }

    /// <summary>A run's size as drawn; <paramref name="size"/> is its paragraph's.</summary>
    private static double SizeOf(DocumentRun run, double size) =>
        (run.Size > 0 ? run.Size : size) * ((run.Style & (RunStyle.Superscript | RunStyle.Subscript)) != 0 ? 0.65 : 1);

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

            body.SetFontSize(SizeOf(run, size), start, length);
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
    private sealed record Line(FormattedText? Body, double Size, double X, double Y, double Height, FormattedText? Marker, double MarkerX);
}

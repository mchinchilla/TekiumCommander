using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Media;
using Tekium.Commander.App.Viewing;

namespace Tekium.Commander.App.Views;

/// <summary>
/// Draws only the lines on screen of a <see cref="TextViewerViewModel"/>, with their numbers (docs/adr/0035 §6). A
/// virtualized list keeps one row object per item it realizes; this keeps none, so a file of millions of lines costs
/// what one screen costs. Scrolls by whole lines down and by pixels sideways; the window's scroll bars bind to it.
/// </summary>
internal sealed class TextLinesView : Control
{
    public static readonly StyledProperty<TextViewerViewModel?> SourceProperty =
        AvaloniaProperty.Register<TextLinesView, TextViewerViewModel?>(nameof(Source));

    /// <summary>The first line on screen, from 0. Clamped to <see cref="MaxTopLine"/>.</summary>
    public static readonly StyledProperty<double> TopLineProperty =
        AvaloniaProperty.Register<TextLinesView, double>(nameof(TopLine), coerce: CoerceTopLine);

    /// <summary>How far the text is scrolled sideways, in pixels. Clamped to <see cref="MaxLeftOffset"/>.</summary>
    public static readonly StyledProperty<double> LeftOffsetProperty =
        AvaloniaProperty.Register<TextLinesView, double>(nameof(LeftOffset), coerce: CoerceLeftOffset);

    public static readonly DirectProperty<TextLinesView, double> MaxTopLineProperty =
        AvaloniaProperty.RegisterDirect<TextLinesView, double>(nameof(MaxTopLine), view => view.MaxTopLine);

    public static readonly DirectProperty<TextLinesView, double> VisibleLinesProperty =
        AvaloniaProperty.RegisterDirect<TextLinesView, double>(nameof(VisibleLines), view => view.VisibleLines);

    public static readonly DirectProperty<TextLinesView, double> MaxLeftOffsetProperty =
        AvaloniaProperty.RegisterDirect<TextLinesView, double>(nameof(MaxLeftOffset), view => view.MaxLeftOffset);

    public static readonly DirectProperty<TextLinesView, double> TextWidthProperty =
        AvaloniaProperty.RegisterDirect<TextLinesView, double>(nameof(TextWidth), view => view.TextWidth);

    public static readonly StyledProperty<FontFamily> FontFamilyProperty = TextElement.FontFamilyProperty.AddOwner<TextLinesView>();

    public static readonly StyledProperty<double> FontSizeProperty = TextElement.FontSizeProperty.AddOwner<TextLinesView>();

    public static readonly StyledProperty<IBrush?> ForegroundProperty = TextElement.ForegroundProperty.AddOwner<TextLinesView>();

    /// <summary>The line numbers' colour.</summary>
    public static readonly StyledProperty<IBrush?> GutterForegroundProperty =
        AvaloniaProperty.Register<TextLinesView, IBrush?>(nameof(GutterForeground));

    /// <summary>Behind the match a search found (docs/adr/0061).</summary>
    public static readonly StyledProperty<IBrush?> MatchBrushProperty =
        AvaloniaProperty.Register<TextLinesView, IBrush?>(nameof(MatchBrush));

    private const double Gap = 12;
    private const double LineSpacing = 1.35;

    private double _maxTopLine;
    private double _visibleLines;
    private double _maxLeftOffset;
    private double _textWidth;
    private double _lineHeight = 18;
    private double _charWidth = 8;
    private Typeface _typeface;

    /// <summary>A match was found and its columns are still to bring into view: its line may not be decoded yet.</summary>
    private bool _revealing;

    static TextLinesView()
    {
        AffectsRender<TextLinesView>(TopLineProperty, LeftOffsetProperty, FontFamilyProperty, FontSizeProperty, ForegroundProperty, GutterForegroundProperty, MatchBrushProperty);
        FocusableProperty.OverrideDefaultValue<TextLinesView>(true);
        ClipToBoundsProperty.OverrideDefaultValue<TextLinesView>(true);
    }

    public TextViewerViewModel? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public double TopLine
    {
        get => GetValue(TopLineProperty);
        set => SetValue(TopLineProperty, value);
    }

    public double LeftOffset
    {
        get => GetValue(LeftOffsetProperty);
        set => SetValue(LeftOffsetProperty, value);
    }

    public double MaxTopLine
    {
        get => _maxTopLine;
        private set => SetAndRaise(MaxTopLineProperty, ref _maxTopLine, value);
    }

    /// <summary>Whole lines that fit on screen.</summary>
    public double VisibleLines
    {
        get => _visibleLines;
        private set => SetAndRaise(VisibleLinesProperty, ref _visibleLines, value);
    }

    public double MaxLeftOffset
    {
        get => _maxLeftOffset;
        private set => SetAndRaise(MaxLeftOffsetProperty, ref _maxLeftOffset, value);
    }

    /// <summary>The width the text has to show in, beside the line numbers: the horizontal scroll bar's viewport.</summary>
    public double TextWidth
    {
        get => _textWidth;
        private set => SetAndRaise(TextWidthProperty, ref _textWidth, value);
    }

    public FontFamily FontFamily
    {
        get => GetValue(FontFamilyProperty);
        set => SetValue(FontFamilyProperty, value);
    }

    public double FontSize
    {
        get => GetValue(FontSizeProperty);
        set => SetValue(FontSizeProperty, value);
    }

    public IBrush? Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public IBrush? GutterForeground
    {
        get => GetValue(GutterForegroundProperty);
        set => SetValue(GutterForegroundProperty, value);
    }

    public IBrush? MatchBrush
    {
        get => GetValue(MatchBrushProperty);
        set => SetValue(MatchBrushProperty, value);
    }

    /// <summary>The first line shown, as an index.</summary>
    public int FirstLine => (int)TopLine;

    public void ScrollLines(int lines) => TopLine += lines;

    public void ScrollPages(int pages) => TopLine += pages * Math.Max(1, VisibleLines - 1);

    public void ScrollToStart()
    {
        TopLine = 0;
        LeftOffset = 0;
    }

    public void ScrollToEnd() => TopLine = MaxTopLine;

    public void ScrollColumns(int columns) => LeftOffset += columns * _charWidth;

    public override void Render(DrawingContext context)
    {
        TextViewerViewModel? source = Source;
        if (source is null)
        {
            return;
        }

        IBrush text = Foreground ?? Brushes.White;
        IBrush gutter = GutterForeground ?? text;
        double gutterWidth = GutterWidth(source);
        int first = FirstLine;
        int count = (int)Math.Ceiling(Bounds.Height / _lineHeight) + 1;
        int lineCount = source.LineCount;
        TextFound? found = source.Found;
        for (int i = 0; i < count && first + i < lineCount; i++)
        {
            int index = first + i;
            double y = i * _lineHeight;
            bool matched = found is { } at && at.Line == index;
            var number = Format((index + 1).ToString(CultureInfo.InvariantCulture), matched ? text : gutter);
            context.DrawText(number, new Point(gutterWidth - Gap - number.Width, y));

            string? line = source.LineAt(index);
            if (string.IsNullOrEmpty(line))
            {
                continue;
            }

            using (context.PushClip(new Rect(gutterWidth, y, Math.Max(0, Bounds.Width - gutterWidth), _lineHeight)))
            {
                var origin = new Point(gutterWidth - LeftOffset, y);
                FormattedText formatted = Format(line, text);
                if (matched && MatchBrush is { } brush && MatchGeometry(formatted, line.Length, origin, found!.Value) is { } behind)
                {
                    context.DrawGeometry(brush, null, behind);
                }

                context.DrawText(formatted, origin);
            }
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SourceProperty)
        {
            if (change.OldValue is TextViewerViewModel old)
            {
                old.LinesArrived -= OnLinesArrived;
                old.PropertyChanged -= OnSourceChanged;
                old.FoundShown -= OnFoundShown;
            }

            if (change.NewValue is TextViewerViewModel source)
            {
                source.LinesArrived += OnLinesArrived;
                source.PropertyChanged += OnSourceChanged;
                source.FoundShown += OnFoundShown;
            }

            _revealing = false;
            UpdateExtent();
        }
        else if (change.Property == TopLineProperty)
        {
            TellSource();
        }
        else if (change.Property == FontFamilyProperty || change.Property == FontSizeProperty)
        {
            Measure();
            UpdateExtent();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Measure();
        UpdateExtent();
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        UpdateExtent();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        bool sideways = e.Delta.X != 0 || e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        if (sideways)
        {
            double delta = e.Delta.X != 0 ? e.Delta.X : e.Delta.Y;
            LeftOffset -= delta * 3 * _charWidth;
        }
        else
        {
            TopLine -= e.Delta.Y * 3;
        }

        e.Handled = true;
    }

    private static double CoerceTopLine(AvaloniaObject target, double value) =>
        Math.Clamp(Math.Floor(value), 0, ((TextLinesView)target).MaxTopLine);

    private static double CoerceLeftOffset(AvaloniaObject target, double value) =>
        Math.Clamp(value, 0, ((TextLinesView)target).MaxLeftOffset);

    private void OnLinesArrived(object? sender, EventArgs e)
    {
        RevealColumns();
        InvalidateVisual();
    }

    /// <summary>Brings the match into view: a third of the way down when it was off screen, where the eye lands.</summary>
    private void OnFoundShown(object? sender, EventArgs e)
    {
        if (Source?.Found is not { } found)
        {
            return;
        }

        if (found.Line < FirstLine || found.Line >= FirstLine + (int)VisibleLines)
        {
            TopLine = found.Line - Math.Floor(VisibleLines / 3);
        }

        _revealing = true;
        RevealColumns();
        InvalidateVisual();
    }

    /// <summary>
    /// Scrolls sideways until the match shows. It is measured on the line as drawn, never by counting characters: wide
    /// and combining characters do not take one cell each. Waits for the line when its block is still being read.
    /// </summary>
    private void RevealColumns()
    {
        if (!_revealing || Source is not { Found: { } found } source)
        {
            _revealing = false;
            return;
        }

        string? line = source.LineAt(found.Line);
        if (line is null)
        {
            return;   // on its way: LinesArrived comes back here
        }

        _revealing = false;
        if (line.Length == 0 || MatchGeometry(Format(line, Brushes.White), line.Length, default, found) is not { } match)
        {
            return;
        }

        Rect bounds = match.Bounds;
        double room = Math.Max(0, TextWidth - Gap);
        if (bounds.Right <= room)
        {
            LeftOffset = 0;   // it shows with the line's start in view: the best place to read it from
        }
        else if (bounds.Left < LeftOffset || bounds.Right > LeftOffset + room)
        {
            LeftOffset = bounds.Left - (room / 3);
        }
    }

    /// <summary>The shape behind <paramref name="found"/> on its line as laid out; null when none of it is shown.</summary>
    private static Geometry? MatchGeometry(FormattedText line, int length, Point origin, TextFound found)
    {
        int start = Math.Min(found.Start, length);
        int count = Math.Min(found.Length, length - start);
        return count > 0 ? line.BuildHighlightGeometry(origin, start, count) : null;
    }

    /// <summary>Tells the source what is on screen: a search starts there once its last match scrolled away.</summary>
    private void TellSource()
    {
        if (Source is { } source)
        {
            source.ViewTop = FirstLine;
            source.ViewLines = (int)VisibleLines;
        }
    }

    private void OnSourceChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(TextViewerViewModel.LineCount) or nameof(TextViewerViewModel.MaxLineLength))
        {
            UpdateExtent();
            InvalidateVisual();
        }
        else if (e.PropertyName is nameof(TextViewerViewModel.Found))
        {
            InvalidateVisual();
        }
    }

    /// <summary>Cell sizes of the monospaced face: every line is measured by its length, never laid out to measure it.</summary>
    private void Measure()
    {
        _typeface = new Typeface(FontFamily);
        var sample = Format("0000000000", Brushes.White);
        _charWidth = sample.Width / 10;
        _lineHeight = Math.Ceiling(FontSize * LineSpacing);
    }

    private void UpdateExtent()
    {
        TextViewerViewModel? source = Source;
        int lineCount = source?.LineCount ?? 0;
        VisibleLines = Math.Max(1, Math.Floor(Bounds.Height / _lineHeight));
        MaxTopLine = Math.Max(0, lineCount - VisibleLines);
        double gutterWidth = source is null ? 0 : GutterWidth(source);
        TextWidth = Math.Max(0, Bounds.Width - gutterWidth);
        MaxLeftOffset = Math.Max(0, ((source?.MaxLineLength ?? 0) * _charWidth) + Gap - TextWidth);
        CoerceValue(TopLineProperty);
        CoerceValue(LeftOffsetProperty);
        TellSource();
    }

    /// <summary>Room for the largest line number, plus a gap before the text.</summary>
    private double GutterWidth(TextViewerViewModel source)
    {
        int digits = Math.Max(3, (int)Math.Floor(Math.Log10(Math.Max(1, source.LineCount))) + 1);
        return (digits * _charWidth) + (2 * Gap);
    }

    private FormattedText Format(string text, IBrush brush) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, _typeface, FontSize, brush);
}

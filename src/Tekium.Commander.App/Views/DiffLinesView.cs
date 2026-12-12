using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Media;
using Tekium.Commander.App.Viewing;
using Tekium.Commander.Core.Diffing;

namespace Tekium.Commander.App.Views;

/// <summary>
/// Draws the rows on screen of a <see cref="DiffViewerViewModel"/> (docs/adr/0064): the left file in one column, the
/// right in the other, each with its line numbers. A changed row is tinted on both sides and the part of the line
/// that differs, between what both lines start and end with, is marked; a line only on one side is tinted there and
/// the other side is left empty. Like <see cref="TextLinesView"/>, it keeps no object per row. Both columns scroll
/// together, down by whole rows and sideways by pixels.
/// </summary>
internal sealed class DiffLinesView : Control
{
    public static readonly StyledProperty<DiffViewerViewModel?> SourceProperty =
        AvaloniaProperty.Register<DiffLinesView, DiffViewerViewModel?>(nameof(Source));

    /// <summary>The first row on screen, from 0. Clamped to <see cref="MaxTopLine"/>.</summary>
    public static readonly StyledProperty<double> TopLineProperty =
        AvaloniaProperty.Register<DiffLinesView, double>(nameof(TopLine), coerce: CoerceTopLine);

    /// <summary>How far both columns are scrolled sideways, in pixels. Clamped to <see cref="MaxLeftOffset"/>.</summary>
    public static readonly StyledProperty<double> LeftOffsetProperty =
        AvaloniaProperty.Register<DiffLinesView, double>(nameof(LeftOffset), coerce: CoerceLeftOffset);

    public static readonly DirectProperty<DiffLinesView, double> MaxTopLineProperty =
        AvaloniaProperty.RegisterDirect<DiffLinesView, double>(nameof(MaxTopLine), view => view.MaxTopLine);

    public static readonly DirectProperty<DiffLinesView, double> VisibleLinesProperty =
        AvaloniaProperty.RegisterDirect<DiffLinesView, double>(nameof(VisibleLines), view => view.VisibleLines);

    public static readonly DirectProperty<DiffLinesView, double> MaxLeftOffsetProperty =
        AvaloniaProperty.RegisterDirect<DiffLinesView, double>(nameof(MaxLeftOffset), view => view.MaxLeftOffset);

    public static readonly DirectProperty<DiffLinesView, double> TextWidthProperty =
        AvaloniaProperty.RegisterDirect<DiffLinesView, double>(nameof(TextWidth), view => view.TextWidth);

    public static readonly StyledProperty<FontFamily> FontFamilyProperty = TextElement.FontFamilyProperty.AddOwner<DiffLinesView>();

    public static readonly StyledProperty<double> FontSizeProperty = TextElement.FontSizeProperty.AddOwner<DiffLinesView>();

    public static readonly StyledProperty<IBrush?> ForegroundProperty = TextElement.ForegroundProperty.AddOwner<DiffLinesView>();

    public static readonly StyledProperty<IBrush?> GutterForegroundProperty =
        AvaloniaProperty.Register<DiffLinesView, IBrush?>(nameof(GutterForeground));

    /// <summary>Behind a row whose line differs on the other side.</summary>
    public static readonly StyledProperty<IBrush?> ChangedBrushProperty =
        AvaloniaProperty.Register<DiffLinesView, IBrush?>(nameof(ChangedBrush));

    /// <summary>Behind the characters that differ within a changed line.</summary>
    public static readonly StyledProperty<IBrush?> ChangedTextBrushProperty =
        AvaloniaProperty.Register<DiffLinesView, IBrush?>(nameof(ChangedTextBrush));

    /// <summary>Behind a line that only the left file has.</summary>
    public static readonly StyledProperty<IBrush?> DeletedBrushProperty =
        AvaloniaProperty.Register<DiffLinesView, IBrush?>(nameof(DeletedBrush));

    /// <summary>Behind a line that only the right file has.</summary>
    public static readonly StyledProperty<IBrush?> InsertedBrushProperty =
        AvaloniaProperty.Register<DiffLinesView, IBrush?>(nameof(InsertedBrush));

    /// <summary>Where a side has no line facing the other's, and the rule between the columns.</summary>
    public static readonly StyledProperty<IBrush?> EmptyBrushProperty =
        AvaloniaProperty.Register<DiffLinesView, IBrush?>(nameof(EmptyBrush));

    private const double Gap = 10;
    private const double Divider = 1;
    private const double LineSpacing = 1.35;

    private double _maxTopLine;
    private double _visibleLines;
    private double _maxLeftOffset;
    private double _textWidth;
    private double _lineHeight = 18;
    private double _charWidth = 8;
    private Typeface _typeface;

    static DiffLinesView()
    {
        AffectsRender<DiffLinesView>(
            TopLineProperty, LeftOffsetProperty, FontFamilyProperty, FontSizeProperty, ForegroundProperty, GutterForegroundProperty,
            ChangedBrushProperty, ChangedTextBrushProperty, DeletedBrushProperty, InsertedBrushProperty, EmptyBrushProperty);
        FocusableProperty.OverrideDefaultValue<DiffLinesView>(true);
        ClipToBoundsProperty.OverrideDefaultValue<DiffLinesView>(true);
    }

    public DiffViewerViewModel? Source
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

    /// <summary>Whole rows that fit on screen.</summary>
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

    /// <summary>The width one column's text has to show in: the horizontal scroll bar's viewport.</summary>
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

    public IBrush? ChangedBrush
    {
        get => GetValue(ChangedBrushProperty);
        set => SetValue(ChangedBrushProperty, value);
    }

    public IBrush? ChangedTextBrush
    {
        get => GetValue(ChangedTextBrushProperty);
        set => SetValue(ChangedTextBrushProperty, value);
    }

    public IBrush? DeletedBrush
    {
        get => GetValue(DeletedBrushProperty);
        set => SetValue(DeletedBrushProperty, value);
    }

    public IBrush? InsertedBrush
    {
        get => GetValue(InsertedBrushProperty);
        set => SetValue(InsertedBrushProperty, value);
    }

    public IBrush? EmptyBrush
    {
        get => GetValue(EmptyBrushProperty);
        set => SetValue(EmptyBrushProperty, value);
    }

    public int FirstLine => (int)TopLine;

    /// <summary>How far down the screen a difference asked for is placed: a third, where the eye lands.</summary>
    private double FocusOffset => Math.Floor(VisibleLines / 3);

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
        if (Source is not { Rows: { } rows } source)
        {
            return;
        }

        IBrush text = Foreground ?? Brushes.White;
        IBrush gutter = GutterForeground ?? text;
        double gutterWidth = GutterWidth(rows);
        double column = ColumnWidth();
        double rightStart = column + Divider;
        int first = FirstLine;
        int count = (int)Math.Ceiling(Bounds.Height / _lineHeight) + 1;
        for (int i = 0; i < count && first + i < rows.Count; i++)
        {
            DiffRow row = rows[first + i];
            double y = i * _lineHeight;
            string? left = row.Left >= 0 ? source.Left.LineAt(row.Left) : null;
            string? right = row.Right >= 0 ? source.Right.LineAt(row.Right) : null;
            (int start, int leftEnd, int rightEnd) = row.Kind == DiffRowKind.Changed && left is not null && right is not null
                ? Differing(left, right)
                : (0, 0, 0);
            (IBrush? leftBack, IBrush? rightBack) = Backs(row.Kind);
            DrawSide(context, 0, column, y, gutterWidth, row.Left, left, leftBack, start, leftEnd, text, gutter);
            DrawSide(context, rightStart, column, y, gutterWidth, row.Right, right, rightBack, start, rightEnd, text, gutter);
        }

        if (EmptyBrush is { } rule)
        {
            context.FillRectangle(rule, new Rect(column, 0, Divider, Bounds.Height));
        }
    }

    /// <summary>What goes behind a row of <paramref name="kind"/>, on the left and on the right.</summary>
    private (IBrush? Left, IBrush? Right) Backs(DiffRowKind kind) => kind switch
    {
        DiffRowKind.Same => (null, null),
        DiffRowKind.Changed => (ChangedBrush, ChangedBrush),
        DiffRowKind.Deleted => (DeletedBrush, EmptyBrush),
        DiffRowKind.Inserted => (EmptyBrush, InsertedBrush),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),   // an enum, not a union
    };

    /// <summary>
    /// Where two lines that differ part ways: the characters both start with, and after them, on each line, where what
    /// both end with begins. Between the two is what changed.
    /// </summary>
    internal static (int Start, int LeftEnd, int RightEnd) Differing(string left, string right)
    {
        int prefix = left.AsSpan().CommonPrefixLength(right);
        int room = Math.Min(left.Length, right.Length) - prefix;
        int suffix = 0;
        while (suffix < room && left[left.Length - 1 - suffix] == right[right.Length - 1 - suffix])
        {
            suffix++;
        }

        return (prefix, left.Length - suffix, right.Length - suffix);
    }

    private void DrawSide(
        DrawingContext context, double x, double width, double y, double gutterWidth, int line, string? content, IBrush? back,
        int start, int end, IBrush text, IBrush gutter)
    {
        if (back is not null)
        {
            context.FillRectangle(back, new Rect(x, y, width, _lineHeight));
        }

        if (line < 0)
        {
            return;
        }

        var number = Format((line + 1).ToString(CultureInfo.InvariantCulture), gutter);
        context.DrawText(number, new Point(x + gutterWidth - Gap - number.Width, y));
        if (string.IsNullOrEmpty(content))
        {
            return;   // empty, or on its way: LinesArrived draws again
        }

        using (context.PushClip(new Rect(x + gutterWidth, y, Math.Max(0, width - gutterWidth), _lineHeight)))
        {
            var origin = new Point(x + gutterWidth - LeftOffset, y);
            FormattedText formatted = Format(content, text);
            if (end > start && ChangedTextBrush is { } brush && formatted.BuildHighlightGeometry(origin, start, end - start) is { } changed)
            {
                context.DrawGeometry(brush, null, changed);
            }

            context.DrawText(formatted, origin);
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SourceProperty)
        {
            if (change.OldValue is DiffViewerViewModel old)
            {
                Unhook(old);
            }

            if (change.NewValue is DiffViewerViewModel source)
            {
                source.PropertyChanged += OnSourceChanged;
                source.RowRequested += OnRowRequested;
                source.Left.LinesArrived += OnLinesArrived;
                source.Right.LinesArrived += OnLinesArrived;
                source.Left.PropertyChanged += OnSideChanged;
                source.Right.PropertyChanged += OnSideChanged;
            }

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
        Math.Clamp(Math.Floor(value), 0, ((DiffLinesView)target).MaxTopLine);

    private static double CoerceLeftOffset(AvaloniaObject target, double value) =>
        Math.Clamp(value, 0, ((DiffLinesView)target).MaxLeftOffset);

    private void Unhook(DiffViewerViewModel source)
    {
        source.PropertyChanged -= OnSourceChanged;
        source.RowRequested -= OnRowRequested;
        source.Left.LinesArrived -= OnLinesArrived;
        source.Right.LinesArrived -= OnLinesArrived;
        source.Left.PropertyChanged -= OnSideChanged;
        source.Right.PropertyChanged -= OnSideChanged;
    }

    private void OnLinesArrived(object? sender, EventArgs e) => InvalidateVisual();

    /// <summary>A difference asked for: a third of the way down, where the eye lands, with the lines' starts in view.</summary>
    private void OnRowRequested(object? sender, int row)
    {
        TopLine = row - FocusOffset;
        LeftOffset = 0;
        InvalidateVisual();
    }

    private void OnSourceChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DiffViewerViewModel.Rows))
        {
            UpdateExtent();
            InvalidateVisual();
        }
    }

    private void OnSideChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(TextViewerViewModel.MaxLineLength))
        {
            UpdateExtent();
        }
    }

    private void TellSource()
    {
        if (Source is { } source)
        {
            source.ViewFocus = FirstLine + (int)FocusOffset;
        }
    }

    private void Measure()
    {
        _typeface = new Typeface(FontFamily);
        var sample = Format("0000000000", Brushes.White);
        _charWidth = sample.Width / 10;
        _lineHeight = Math.Ceiling(FontSize * LineSpacing);
    }

    private void UpdateExtent()
    {
        DiffViewerViewModel? source = Source;
        DiffRows? rows = source?.Rows;
        VisibleLines = Math.Max(1, Math.Floor(Bounds.Height / _lineHeight));
        MaxTopLine = Math.Max(0, (rows?.Count ?? 0) - VisibleLines);
        double gutterWidth = rows is null ? 0 : GutterWidth(rows);
        TextWidth = Math.Max(0, ColumnWidth() - gutterWidth);
        MaxLeftOffset = Math.Max(0, ((source?.MaxLineLength ?? 0) * _charWidth) + Gap - TextWidth);
        CoerceValue(TopLineProperty);
        CoerceValue(LeftOffsetProperty);
        TellSource();
    }

    /// <summary>Each column: half the width, less the rule between them.</summary>
    private double ColumnWidth() => Math.Max(0, (Bounds.Width - Divider) / 2);

    /// <summary>Room for the largest line number, plus a gap on each side; the same on both columns, so they line up.</summary>
    private double GutterWidth(DiffRows rows)
    {
        int digits = Math.Max(3, (int)Math.Floor(Math.Log10(Math.Max(1, rows.Count))) + 1);
        return (digits * _charWidth) + (2 * Gap);
    }

    private FormattedText Format(string text, IBrush brush) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, _typeface, FontSize, brush);
}

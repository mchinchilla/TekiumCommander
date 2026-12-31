using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Tekium.Commander.App.Viewing;
using Tekium.Commander.Core.Diffing;
using Tekium.Commander.Core.Search;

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

    /// <summary>Behind the text selected, on the side it is selected on (docs/adr/0068).</summary>
    public static readonly StyledProperty<IBrush?> SelectionBrushProperty =
        AvaloniaProperty.Register<DiffLinesView, IBrush?>(nameof(SelectionBrush));

    /// <summary>How often the view scrolls while a drag is held past its column's edge.</summary>
    private static readonly TimeSpan DragScrollInterval = TimeSpan.FromMilliseconds(50);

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
    private readonly DispatcherTimer _dragScroll;

    /// <summary>The side a drag began on, and stays on whatever column it passes over; null when there is no drag.</summary>
    private TextViewerViewModel? _dragSide;
    private Point _dragAt;

    static DiffLinesView()
    {
        AffectsRender<DiffLinesView>(
            TopLineProperty, LeftOffsetProperty, FontFamilyProperty, FontSizeProperty, ForegroundProperty, GutterForegroundProperty,
            ChangedBrushProperty, ChangedTextBrushProperty, DeletedBrushProperty, InsertedBrushProperty, EmptyBrushProperty, SelectionBrushProperty);
        FocusableProperty.OverrideDefaultValue<DiffLinesView>(true);
        ClipToBoundsProperty.OverrideDefaultValue<DiffLinesView>(true);
    }

    public DiffLinesView()
    {
        _dragScroll = new DispatcherTimer { Interval = DragScrollInterval };
        _dragScroll.Tick += (_, _) => DragScroll();
    }

    public IBrush? SelectionBrush
    {
        get => GetValue(SelectionBrushProperty);
        set => SetValue(SelectionBrushProperty, value);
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
        // Avalonia gives the pointer only where something is drawn: past the lines' ends too (docs/adr/0068).
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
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
            DrawSide(context, 0, column, y, gutterWidth, row.Left, left, leftBack, start, leftEnd, text, gutter, source.Left.Selection);
            DrawSide(context, rightStart, column, y, gutterWidth, row.Right, right, rightBack, start, rightEnd, text, gutter, source.Right.Selection);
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
        int start, int end, IBrush text, IBrush gutter, TextSelection? selection)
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
        if (content is null)
        {
            return;   // on its way: LinesArrived draws again
        }

        using (context.PushClip(new Rect(x + gutterWidth, y, Math.Max(0, width - gutterWidth), _lineHeight)))
        {
            var origin = new Point(x + gutterWidth - LeftOffset, y);
            FormattedText? formatted = content.Length > 0 ? Format(content, text) : null;
            if (selection is { } selected && SelectionBrush is { } marked)
            {
                LineText.DrawSelection(context, marked, selected, line, content.Length, formatted, origin, _lineHeight, _charWidth / 2);
            }

            if (formatted is null)
            {
                return;
            }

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
                EndDrag();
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

    /// <summary>As in the text viewer, on the side clicked: a click starts a selection, two take the word, three the line.</summary>
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        if (Source is not { Rows.Count: > 0 } source)
        {
            return;
        }

        Point point = e.GetPosition(this);
        TextViewerViewModel side = point.X < ColumnWidth() ? source.Left : source.Right;
        source.ActiveSide = side;   // with the right button too: its menu selects all of the side it opened on
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        e.Handled = true;
        TextPosition at = HitTest(source, side, point, out int character);
        if (e.ClickCount >= 3 && character >= 0)
        {
            side.SelectLine(at.Line);
            return;
        }

        if (e.ClickCount == 2 && character >= 0)
        {
            side.SelectWord(at with { Column = character });
            return;
        }

        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            side.ExtendSelection(at);
        }
        else
        {
            side.Select(at, at);
        }

        _dragSide = side;
        _dragAt = point;
        e.Pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_dragSide is not { } side || Source is not { Rows: not null } source)
        {
            return;
        }

        _dragAt = e.GetPosition(this);
        side.ExtendSelection(HitTest(source, side, _dragAt, out _));
        _dragScroll.IsEnabled = !TextArea(source, side).Contains(_dragAt);
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        EndDrag();
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        EndDrag();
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

    private void EndDrag()
    {
        _dragSide = null;
        _dragScroll.Stop();
    }

    /// <summary>One step towards where the drag is held, faster the farther it is, and the selection follows.</summary>
    private void DragScroll()
    {
        if (_dragSide is not { } side || Source is not { Rows: not null } source)
        {
            EndDrag();
            return;
        }

        Rect area = TextArea(source, side);
        double down = _dragAt.Y < area.Top ? _dragAt.Y - area.Top : Math.Max(0, _dragAt.Y - area.Bottom);
        double across = _dragAt.X < area.Left ? _dragAt.X - area.Left : Math.Max(0, _dragAt.X - area.Right);
        if (down != 0)
        {
            TopLine += Math.Sign(down) * Math.Ceiling(Math.Abs(down) / _lineHeight);
        }

        LeftOffset += across;
        side.ExtendSelection(HitTest(source, side, _dragAt, out _));
    }

    /// <summary>Where a side's text is drawn, beside its line numbers.</summary>
    private Rect TextArea(DiffViewerViewModel source, TextViewerViewModel side)
    {
        double gutter = GutterWidth(source.Rows!);
        double start = side == source.Left ? 0 : ColumnWidth() + Divider;
        return new Rect(start + gutter, 0, Math.Max(0, ColumnWidth() - gutter), Bounds.Height);
    }

    /// <summary>
    /// The place in a side's file nearest to a point, held within the rows on screen. Where that side has no line, the
    /// end of the one above, and no character (-1): the row is only there to face the other side's.
    /// </summary>
    private TextPosition HitTest(DiffViewerViewModel source, TextViewerViewModel side, Point point, out int character)
    {
        character = 0;
        DiffRows rows = source.Rows!;
        bool left = side == source.Left;
        double y = Math.Clamp(point.Y, 0, Math.Max(0, Bounds.Height - 1));
        int row = Math.Clamp(FirstLine + (int)(y / _lineHeight), 0, rows.Count - 1);
        int line = left ? rows[row].Left : rows[row].Right;
        if (line < 0)
        {
            character = -1;
            int above = rows.LinesAbove(row, left);
            return above > 0 ? new TextPosition(above - 1, int.MaxValue) : default;
        }

        return side.LineAt(line) is { } text
            ? new TextPosition(line, LineText.ColumnAt(text, _typeface, FontSize, point.X - TextArea(source, side).X + LeftOffset, out character))
            : new TextPosition(line, 0);
    }

    /// <summary>Where a column of a row is drawn on a side, halfway down: what tests click on.</summary>
    internal Point PointOf(TextViewerViewModel side, int row, int column)
    {
        DiffViewerViewModel source = Source!;
        int line = side == source.Left ? source.Rows![row].Left : source.Rows![row].Right;
        string text = line < 0 ? string.Empty : side.LineAt(line) ?? string.Empty;
        double x = text.Length > 0 ? LineText.StartOf(Format(text, Brushes.White), Math.Min(column, text.Length)) : 0;
        return new Point(TextArea(source, side).X - LeftOffset + x, (row - FirstLine + 0.5) * _lineHeight);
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
        else if (e.PropertyName is nameof(TextViewerViewModel.Selection))
        {
            InvalidateVisual();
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

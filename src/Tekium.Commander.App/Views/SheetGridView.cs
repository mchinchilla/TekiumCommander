using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;
using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.App.Viewing;
using Tekium.Commander.Core.Sheets;

namespace Tekium.Commander.App.Views;

/// <summary>
/// Draws the cells on screen of a <see cref="SheetViewerViewModel"/>'s sheet as a spreadsheet does (docs/adr/0039 §5):
/// headers, frozen rows and columns, fills, borders, merged ranges, text running into empty neighbours, numbers too
/// wide shown as <c>###</c>. Keeps no object per cell: a sheet of millions costs what one screen costs. Lays out in
/// the sheet's own direction, whatever the interface's: column A is on the right in a right-to-left sheet.
/// </summary>
internal sealed class SheetGridView : Control
{
    public static readonly StyledProperty<SheetViewerViewModel?> SourceProperty =
        AvaloniaProperty.Register<SheetGridView, SheetViewerViewModel?>(nameof(Source));

    /// <summary>1 is the sheet's own size: a point is 4/3 of a pixel, as a spreadsheet shows it at 100 %.</summary>
    public static readonly StyledProperty<double> ZoomProperty =
        AvaloniaProperty.Register<SheetGridView, double>(nameof(Zoom), 1);

    /// <summary>How far the rows below the frozen ones are scrolled, in pixels.</summary>
    public static readonly StyledProperty<double> VerticalOffsetProperty =
        AvaloniaProperty.Register<SheetGridView, double>(nameof(VerticalOffset), coerce: CoerceVertical);

    /// <summary>How far the columns after the frozen ones are scrolled, in pixels.</summary>
    public static readonly StyledProperty<double> HorizontalOffsetProperty =
        AvaloniaProperty.Register<SheetGridView, double>(nameof(HorizontalOffset), coerce: CoerceHorizontal);

    public static readonly DirectProperty<SheetGridView, double> MaxVerticalOffsetProperty =
        AvaloniaProperty.RegisterDirect<SheetGridView, double>(nameof(MaxVerticalOffset), view => view.MaxVerticalOffset);

    public static readonly DirectProperty<SheetGridView, double> MaxHorizontalOffsetProperty =
        AvaloniaProperty.RegisterDirect<SheetGridView, double>(nameof(MaxHorizontalOffset), view => view.MaxHorizontalOffset);

    public static readonly DirectProperty<SheetGridView, double> ViewportHeightProperty =
        AvaloniaProperty.RegisterDirect<SheetGridView, double>(nameof(ViewportHeight), view => view.ViewportHeight);

    public static readonly DirectProperty<SheetGridView, double> ViewportWidthProperty =
        AvaloniaProperty.RegisterDirect<SheetGridView, double>(nameof(ViewportWidth), view => view.ViewportWidth);

    public static readonly StyledProperty<FontFamily> FontFamilyProperty = TextElement.FontFamilyProperty.AddOwner<SheetGridView>();

    /// <summary>The face for cells whose font is fixed-width.</summary>
    public static readonly StyledProperty<FontFamily?> MonospaceFontFamilyProperty =
        AvaloniaProperty.Register<SheetGridView, FontFamily?>(nameof(MonospaceFontFamily));

    /// <summary>The selection's colour.</summary>
    public static readonly StyledProperty<IBrush?> SelectionBrushProperty =
        AvaloniaProperty.Register<SheetGridView, IBrush?>(nameof(SelectionBrush));

    /// <summary>A cell's text where the sheet gives none, in points: the spreadsheet default.</summary>
    private const double DefaultFontSize = 11;

    private const double HeaderHeight = 22;
    private const double HeaderFontSize = 11;
    private const double Padding = 3;

    /// <summary>Formatted texts kept between frames; past this many they are dropped and made again.</summary>
    private const int MaxCached = 8192;

    private static readonly IBrush Paper = Brushes.White;
    private static readonly IBrush Ink = new ImmutableSolidColorBrush(Color.FromRgb(0x1F, 0x1F, 0x1F));
    private static readonly IBrush HeaderBackground = new ImmutableSolidColorBrush(Color.FromRgb(0xF3, 0xF4, 0xF6));
    private static readonly IBrush HeaderSelected = new ImmutableSolidColorBrush(Color.FromRgb(0xDD, 0xE3, 0xEA));
    private static readonly IBrush HeaderInk = new ImmutableSolidColorBrush(Color.FromRgb(0x55, 0x58, 0x60));
    private static readonly IPen GridLine = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromRgb(0xE2, 0xE3, 0xE6)), 1);
    private static readonly IPen HeaderLine = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromRgb(0xC8, 0xCA, 0xD0)), 1);
    private static readonly IPen BorderLine = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromRgb(0x1F, 0x1F, 0x1F)), 1);
    private static readonly IPen FrozenLine = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromRgb(0x9A, 0x9D, 0xA6)), 1.5);

    private readonly Dictionary<long, FormattedText> _texts = [];
    private readonly Dictionary<uint, IBrush> _brushes = [];
    private readonly List<CellRange> _visibleMerged = [];
    private SheetViewerViewModel? _source;
    private double _maxVerticalOffset;
    private double _maxHorizontalOffset;
    private double _viewportHeight;
    private double _viewportWidth;
    private double _gutterWidth = 40;
    private double _fontFit;

    /// <summary>Scrolls while a drag is held past an edge: the pointer says nothing more when it does not move.</summary>
    private readonly DispatcherTimer _dragScroll;

    /// <summary>The left button is down and moving extends the selection.</summary>
    private bool _dragging;
    private Point _dragAt;

    static SheetGridView()
    {
        AffectsRender<SheetGridView>(ZoomProperty, VerticalOffsetProperty, HorizontalOffsetProperty, FontFamilyProperty, SelectionBrushProperty);
        FocusableProperty.OverrideDefaultValue<SheetGridView>(true);
        ClipToBoundsProperty.OverrideDefaultValue<SheetGridView>(true);
    }

    public SheetGridView()
    {
        _dragScroll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        _dragScroll.Tick += (_, _) => DragScroll();
    }

    public SheetViewerViewModel? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public double Zoom
    {
        get => GetValue(ZoomProperty);
        set => SetValue(ZoomProperty, value);
    }

    public double VerticalOffset
    {
        get => GetValue(VerticalOffsetProperty);
        set => SetValue(VerticalOffsetProperty, value);
    }

    public double HorizontalOffset
    {
        get => GetValue(HorizontalOffsetProperty);
        set => SetValue(HorizontalOffsetProperty, value);
    }

    public double MaxVerticalOffset
    {
        get => _maxVerticalOffset;
        private set => SetAndRaise(MaxVerticalOffsetProperty, ref _maxVerticalOffset, value);
    }

    public double MaxHorizontalOffset
    {
        get => _maxHorizontalOffset;
        private set => SetAndRaise(MaxHorizontalOffsetProperty, ref _maxHorizontalOffset, value);
    }

    /// <summary>The height the scrolling rows show in: the vertical scroll bar's viewport.</summary>
    public double ViewportHeight
    {
        get => _viewportHeight;
        private set => SetAndRaise(ViewportHeightProperty, ref _viewportHeight, value);
    }

    /// <summary>The width the scrolling columns show in: the horizontal scroll bar's viewport.</summary>
    public double ViewportWidth
    {
        get => _viewportWidth;
        private set => SetAndRaise(ViewportWidthProperty, ref _viewportWidth, value);
    }

    public FontFamily FontFamily
    {
        get => GetValue(FontFamilyProperty);
        set => SetValue(FontFamilyProperty, value);
    }

    public FontFamily? MonospaceFontFamily
    {
        get => GetValue(MonospaceFontFamilyProperty);
        set => SetValue(MonospaceFontFamilyProperty, value);
    }

    public IBrush? SelectionBrush
    {
        get => GetValue(SelectionBrushProperty);
        set => SetValue(SelectionBrushProperty, value);
    }

    /// <summary>Pixels per point at this zoom.</summary>
    private double Scale => Zoom * 96 / 72;

    /// <summary>Whole rows the scrolling part shows at the default height: a page for PgUp and PgDn.</summary>
    public int PageRows => _source is null ? 1 : Math.Max(1, (int)(ViewportHeight / (_source.Rows.DefaultSize * Scale)) - 1);

    /// <summary>The cell under a point of this control, if any.</summary>
    public (int Row, int Column)? CellAt(Point point)
    {
        if (_source is not { } source)
        {
            return null;
        }

        double x = source.Sheet.RightToLeft ? Bounds.Width - point.X : point.X;
        if (x < _gutterWidth || point.Y < HeaderHeight)
        {
            return null;
        }

        return (Index(source.Rows, source.Sheet.FrozenRows, point.Y - HeaderHeight, VerticalOffset),
            Index(source.Columns, source.Sheet.FrozenColumns, x - _gutterWidth, HorizontalOffset));
    }

    /// <summary>Where a cell is drawn now, in this control's coordinates; empty with no sheet.</summary>
    public Rect CellBounds(int row, int column) =>
        _source is { } source ? Mirror(CellRect(source, row, column, row, column)) : default;

    public override void Render(DrawingContext context)
    {
        if (_source is not { } source)
        {
            return;
        }

        Worksheet sheet = source.Sheet;
        double scale = Scale;
        UpdateGutter(source);
        double width = Bounds.Width;
        double height = Bounds.Height;
        context.FillRectangle(Paper, new Rect(Bounds.Size));

        int frozenRows = sheet.FrozenRows;
        int frozenColumns = sheet.FrozenColumns;
        double frozenHeight = source.Rows.Start(frozenRows) * scale;
        double frozenWidth = source.Columns.Start(frozenColumns) * scale;
        (int firstRow, int lastRow) = Visible(source.Rows, frozenRows, VerticalOffset, height - HeaderHeight - frozenHeight, scale);
        (int firstColumn, int lastColumn) = Visible(source.Columns, frozenColumns, HorizontalOffset, width - _gutterWidth - frozenWidth, scale);

        // Four quarters: frozen corner, frozen rows, frozen columns, and the part that scrolls both ways.
        var body = new Rect(_gutterWidth, HeaderHeight, Math.Max(0, width - _gutterWidth), Math.Max(0, height - HeaderHeight));
        double splitX = _gutterWidth + frozenWidth;
        double splitY = HeaderHeight + frozenHeight;
        if (frozenRows > 0 && frozenColumns > 0)
        {
            Quarter(context, source, 0, frozenRows - 1, 0, frozenColumns - 1, new Rect(body.X, body.Y, frozenWidth, frozenHeight));
        }

        if (frozenRows > 0)
        {
            Quarter(context, source, 0, frozenRows - 1, firstColumn, lastColumn, new Rect(splitX, body.Y, Math.Max(0, body.Right - splitX), frozenHeight));
        }

        if (frozenColumns > 0)
        {
            Quarter(context, source, firstRow, lastRow, 0, frozenColumns - 1, new Rect(body.X, splitY, frozenWidth, Math.Max(0, body.Bottom - splitY)));
        }

        Quarter(context, source, firstRow, lastRow, firstColumn, lastColumn, new Rect(splitX, splitY, Math.Max(0, body.Right - splitX), Math.Max(0, body.Bottom - splitY)));

        if (frozenRows > 0)
        {
            context.DrawLine(FrozenLine, Mirror(new Point(_gutterWidth, splitY)), Mirror(new Point(width, splitY)));
        }

        if (frozenColumns > 0)
        {
            context.DrawLine(FrozenLine, Mirror(new Point(splitX, HeaderHeight)), Mirror(new Point(splitX, height)));
        }

        Headers(context, source, firstRow, lastRow, firstColumn, lastColumn);
    }

    /// <summary>Scrolls so the selected cell, or the end the selection was extended to, is in view, unless it is frozen.</summary>
    public void BringSelectionIntoView()
    {
        if (_source is not { } source)
        {
            return;
        }

        double scale = Scale;
        Worksheet sheet = source.Sheet;
        CellRange cell = source.MergedAt(source.ExtentRow, source.ExtentColumn)
            ?? new CellRange(source.ExtentRow, source.ExtentColumn, source.ExtentRow, source.ExtentColumn);
        if (cell.FirstRow >= sheet.FrozenRows)
        {
            double top = (source.Rows.Start(cell.FirstRow) - source.Rows.Start(sheet.FrozenRows)) * scale;
            double bottom = (source.Rows.Start(cell.LastRow + 1) - source.Rows.Start(sheet.FrozenRows)) * scale;
            VerticalOffset = top < VerticalOffset ? top : bottom > VerticalOffset + ViewportHeight ? Math.Min(top, bottom - ViewportHeight) : VerticalOffset;
        }

        if (cell.FirstColumn >= sheet.FrozenColumns)
        {
            double start = (source.Columns.Start(cell.FirstColumn) - source.Columns.Start(sheet.FrozenColumns)) * scale;
            double end = (source.Columns.Start(cell.LastColumn + 1) - source.Columns.Start(sheet.FrozenColumns)) * scale;
            HorizontalOffset = start < HorizontalOffset ? start : end > HorizontalOffset + ViewportWidth ? Math.Min(start, end - ViewportWidth) : HorizontalOffset;
        }

        InvalidateVisual();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SourceProperty)
        {
            if (_source is not null)
            {
                _source.PropertyChanged -= OnSourceChanged;
            }

            _source = change.NewValue as SheetViewerViewModel;
            if (_source is not null)
            {
                _source.PropertyChanged += OnSourceChanged;
            }

            EndDrag();
            Reset();
        }
        else if (change.Property == ZoomProperty || change.Property == FontFamilyProperty || change.Property == MonospaceFontFamilyProperty)
        {
            _texts.Clear();
            _fontFit = 0;
            UpdateExtent();
        }
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        UpdateExtent();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        PointerPointProperties buttons = e.GetCurrentPoint(this).Properties;
        if (CellAt(e.GetPosition(this)) is not { } cell || _source is not { } source)
        {
            return;
        }

        if (buttons.IsRightButtonPressed)
        {
            // For the menu: what is selected stays, unless the click is elsewhere.
            CellRange range = source.Range;
            if (cell.Row < range.FirstRow || cell.Row > range.LastRow || cell.Column < range.FirstColumn || cell.Column > range.LastColumn)
            {
                source.Select(cell.Row, cell.Column);
            }

            return;
        }

        if (!buttons.IsLeftButtonPressed)
        {
            return;
        }

        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            source.ExtendTo(cell.Row, cell.Column);
        }
        else
        {
            source.Select(cell.Row, cell.Column);
        }

        _dragging = true;
        _dragAt = e.GetPosition(this);
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_dragging)
        {
            return;
        }

        _dragAt = e.GetPosition(this);
        ExtendToDrag();
        _dragScroll.IsEnabled = !Body().Contains(Logical(_dragAt));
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

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        EndDrag();
    }

    private void EndDrag()
    {
        _dragging = false;
        _dragScroll.Stop();
    }

    /// <summary>Where the cells are drawn, past the headers, laid out from the start side.</summary>
    private Rect Body() => new(_gutterWidth, HeaderHeight, Math.Max(1, Bounds.Width - _gutterWidth), Math.Max(1, Bounds.Height - HeaderHeight));

    /// <summary>A point on screen, laid out from the start side; its own inverse, as <see cref="Mirror(Point)"/>.</summary>
    private Point Logical(Point point) => Mirror(point);

    /// <summary>Takes the selection to the cell on screen nearest to where the drag is, when that is another one.</summary>
    private void ExtendToDrag()
    {
        Rect body = Body();
        Point at = Logical(_dragAt);
        var held = new Point(Math.Clamp(at.X, body.Left, body.Right - 1), Math.Clamp(at.Y, body.Top, body.Bottom - 1));
        if (_source is { } source && CellAt(Mirror(held)) is { } cell && (cell.Row != source.ExtentRow || cell.Column != source.ExtentColumn))
        {
            source.ExtendTo(cell.Row, cell.Column);
        }
    }

    /// <summary>One step towards where the drag is held, faster the farther it is, and the selection follows.</summary>
    private void DragScroll()
    {
        if (!_dragging)
        {
            EndDrag();
            return;
        }

        Rect body = Body();
        Point at = Logical(_dragAt);
        VerticalOffset += Math.Min(0, at.Y - body.Top) + Math.Max(0, at.Y - body.Bottom);
        HorizontalOffset += Math.Min(0, at.X - body.Left) + Math.Max(0, at.X - body.Right);
        ExtendToDrag();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (_source is not { } source)
        {
            return;
        }

        double step = 3 * source.Rows.DefaultSize * Scale;
        bool sideways = e.Delta.X != 0 || e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        if (sideways)
        {
            HorizontalOffset -= (e.Delta.X != 0 ? e.Delta.X : e.Delta.Y) * step;
        }
        else
        {
            VerticalOffset -= e.Delta.Y * step;
        }

        e.Handled = true;
    }

    private static double CoerceVertical(AvaloniaObject target, double value) =>
        Math.Clamp(value, 0, ((SheetGridView)target).MaxVerticalOffset);

    private static double CoerceHorizontal(AvaloniaObject target, double value) =>
        Math.Clamp(value, 0, ((SheetGridView)target).MaxHorizontalOffset);

    private void OnSourceChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SheetViewerViewModel.Sheet))
        {
            Reset();
        }
        else if (e.PropertyName is nameof(SheetViewerViewModel.SelectedRow) or nameof(SheetViewerViewModel.SelectedColumn) or nameof(SheetViewerViewModel.Range))
        {
            UpdateExtent();   // the selection may go past the last cell with content, and must stay reachable
        }
    }

    private void Reset()
    {
        _texts.Clear();
        _maxVerticalOffset = double.MaxValue;
        _maxHorizontalOffset = double.MaxValue;
        VerticalOffset = 0;
        HorizontalOffset = 0;
        UpdateExtent();
        InvalidateVisual();
    }

    /// <summary>How far each part can scroll: past the last row and column that hold something or the selection, by two more.</summary>
    private void UpdateExtent()
    {
        if (_source is not { } source)
        {
            return;
        }

        UpdateGutter(source);
        double scale = Scale;
        Worksheet sheet = source.Sheet;
        double frozenHeight = source.Rows.Start(sheet.FrozenRows) * scale;
        double frozenWidth = source.Columns.Start(sheet.FrozenColumns) * scale;
        ViewportHeight = Math.Max(0, Bounds.Height - HeaderHeight - frozenHeight);
        ViewportWidth = Math.Max(0, Bounds.Width - _gutterWidth - frozenWidth);
        int lastRow = Math.Max(Math.Max(sheet.RowCount, sheet.FrozenRows), source.Range.LastRow + 1);
        int lastColumn = Math.Max(Math.Max(sheet.ColumnCount, sheet.FrozenColumns), source.Range.LastColumn + 1);
        double rows = (source.Rows.Start(lastRow + 2) - source.Rows.Start(sheet.FrozenRows)) * scale;
        double columns = (source.Columns.Start(lastColumn + 2) - source.Columns.Start(sheet.FrozenColumns)) * scale;
        MaxVerticalOffset = Math.Max(0, rows - ViewportHeight);
        MaxHorizontalOffset = Math.Max(0, columns - ViewportWidth);
        CoerceValue(VerticalOffsetProperty);
        CoerceValue(HorizontalOffsetProperty);
        InvalidateVisual();
    }

    /// <summary>Room for the row numbers on screen, at least four digits.</summary>
    private void UpdateGutter(SheetViewerViewModel source)
    {
        int digits = Math.Max(4, (int)Math.Floor(Math.Log10(Math.Max(1, source.Sheet.RowCount + 50))) + 1);
        _gutterWidth = digits * 7.5 + 12;
    }

    /// <summary>The scrolling lines in view: from the one at the offset to the one at the viewport's end.</summary>
    private static (int First, int Last) Visible(SheetAxis axis, int frozen, double offset, double viewport, double scale)
    {
        double start = axis.Start(frozen) + offset / scale;
        int first = Math.Max(frozen, axis.IndexAt(start));
        int last = Math.Max(first, axis.IndexAt(start + Math.Max(0, viewport) / scale));
        return (first, last);
    }

    /// <summary>The line under a point <paramref name="along"/> pixels from the body's start: frozen lines first, then the scrolled ones.</summary>
    private int Index(SheetAxis axis, int frozen, double along, double offset)
    {
        double scale = Scale;
        double frozenSize = axis.Start(frozen) * scale;
        return along < frozenSize
            ? Math.Min(frozen - 1, axis.IndexAt(along / scale))
            : Math.Max(frozen, axis.IndexAt(axis.Start(frozen) + (along - frozenSize + offset) / scale));
    }

    /// <summary>Where a line starts on screen, along its axis: frozen lines stay put, the rest scroll.</summary>
    private static double Along(SheetAxis axis, int frozen, int index, double offset, double origin, double scale) =>
        index < frozen
            ? origin + axis.Start(index) * scale
            : origin + axis.Start(frozen) * scale + (axis.Start(index) - axis.Start(frozen)) * scale - offset;

    private Rect CellRect(SheetViewerViewModel source, int firstRow, int firstColumn, int lastRow, int lastColumn)
    {
        double scale = Scale;
        Worksheet sheet = source.Sheet;
        double top = Along(source.Rows, sheet.FrozenRows, firstRow, VerticalOffset, HeaderHeight, scale);
        double bottom = Along(source.Rows, sheet.FrozenRows, lastRow, VerticalOffset, HeaderHeight, scale) + source.Rows.Size(lastRow) * scale;
        double left = Along(source.Columns, sheet.FrozenColumns, firstColumn, HorizontalOffset, _gutterWidth, scale);
        double right = Along(source.Columns, sheet.FrozenColumns, lastColumn, HorizontalOffset, _gutterWidth, scale) + source.Columns.Size(lastColumn) * scale;
        return new Rect(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
    }

    /// <summary>A rectangle laid out from the start side, placed on screen: mirrored in a right-to-left sheet.</summary>
    private Rect Mirror(Rect logical) =>
        _source?.Sheet.RightToLeft == true ? new Rect(Bounds.Width - logical.Right, logical.Y, logical.Width, logical.Height) : logical;

    private Point Mirror(Point logical) =>
        _source?.Sheet.RightToLeft == true ? new Point(Bounds.Width - logical.X, logical.Y) : logical;

    /// <summary>One quarter of the body: grid lines, then fills, then borders and text, so text runs over its neighbours' fills.</summary>
    private void Quarter(DrawingContext context, SheetViewerViewModel source, int firstRow, int lastRow, int firstColumn, int lastColumn, Rect clip)
    {
        if (clip.Width <= 0 || clip.Height <= 0)
        {
            return;
        }

        Worksheet sheet = source.Sheet;
        using DrawingContext.PushedState clipped = context.PushClip(Mirror(clip));
        if (sheet.ShowGridLines)
        {
            GridLines(context, source, firstRow, lastRow, firstColumn, lastColumn, clip);
        }

        _visibleMerged.Clear();
        foreach (CellRange range in sheet.Merged)
        {
            if (range.LastRow >= firstRow && range.FirstRow <= lastRow && range.LastColumn >= firstColumn && range.FirstColumn <= lastColumn)
            {
                _visibleMerged.Add(range);
            }
        }

        ReadOnlySpan<SheetCell> cells = sheet.Cells.Span;
        for (int pass = 0; pass < 2; pass++)
        {
            foreach (CellRange range in _visibleMerged)
            {
                Merged(context, source, range, pass, clip);
            }

            for (int row = firstRow; row <= lastRow; row++)
            {
                if (source.Rows.Size(row) <= 0)
                {
                    continue;
                }

                for (int at = source.FirstCellAtOrAfter(row, firstColumn); at < cells.Length && cells[at].Row == row && cells[at].Column <= lastColumn; at++)
                {
                    ref readonly SheetCell cell = ref cells[at];
                    if (source.Columns.Size(cell.Column) <= 0 || InMerged(cell.Row, cell.Column))
                    {
                        continue;
                    }

                    Rect rect = CellRect(source, row, cell.Column, row, cell.Column);
                    CellStyle style = source.Style(cell.Style);
                    if (pass == 0)
                    {
                        Fill(context, style, rect);
                    }
                    else
                    {
                        Borders(context, style, rect);
                        if (cell.Kind != CellKind.Blank)
                        {
                            Text(context, source, cell, style, rect, Overflow(source, cells, at, rect, clip), row);
                        }
                    }
                }
            }
        }

        Selection(context, source, firstRow, firstColumn, clip);
    }

    /// <summary>
    /// The selection's part in one quarter. A range may go on from the frozen part into the one that scrolls: each quarter
    /// draws only the cells it holds, and leaves open the side where the range goes on.
    /// </summary>
    private void Selection(DrawingContext context, SheetViewerViewModel source, int firstRow, int firstColumn, Rect clip)
    {
        Worksheet sheet = source.Sheet;
        CellRange range = source.Range;
        (int minRow, int maxRow) = firstRow < sheet.FrozenRows ? (0, sheet.FrozenRows - 1) : (sheet.FrozenRows, int.MaxValue);
        (int minColumn, int maxColumn) = firstColumn < sheet.FrozenColumns ? (0, sheet.FrozenColumns - 1) : (sheet.FrozenColumns, int.MaxValue);
        var part = new CellRange(
            Math.Max(range.FirstRow, minRow), Math.Max(range.FirstColumn, minColumn), Math.Min(range.LastRow, maxRow), Math.Min(range.LastColumn, maxColumn));
        if (part.FirstRow > part.LastRow || part.FirstColumn > part.LastColumn)
        {
            return;
        }

        const double Beyond = 8;   // past the clip: an edge there does not show
        IBrush brush = SelectionBrush ?? Brushes.DodgerBlue;
        Rect cells = CellRect(source, part.FirstRow, part.FirstColumn, part.LastRow, part.LastColumn);
        Rect edge = cells.Deflate(1);
        double left = part.FirstColumn > range.FirstColumn ? clip.Left - Beyond : edge.Left;
        double top = part.FirstRow > range.FirstRow ? clip.Top - Beyond : edge.Top;
        double right = part.LastColumn < range.LastColumn ? clip.Right + Beyond : edge.Right;
        double bottom = part.LastRow < range.LastRow ? clip.Bottom + Beyond : edge.Bottom;
        Rect shown = new Rect(new Point(left, top), new Point(Math.Max(left, right), Math.Max(top, bottom))).Intersect(clip.Inflate(Beyond));
        if (source.HasRange)
        {
            using (context.PushOpacity(0.16))
            {
                context.FillRectangle(brush, Mirror(shown));
            }

            // The cell the range was extended from: the one the footer shows and a search goes on from.
            CellRange active = source.MergedAt(source.SelectedRow, source.SelectedColumn)
                ?? new CellRange(source.SelectedRow, source.SelectedColumn, source.SelectedRow, source.SelectedColumn);
            if (active.FirstRow >= part.FirstRow && active.FirstRow <= part.LastRow && active.FirstColumn >= part.FirstColumn && active.FirstColumn <= part.LastColumn)
            {
                Rect cell = CellRect(source, active.FirstRow, active.FirstColumn, active.LastRow, active.LastColumn);
                context.DrawRectangle(new Pen(brush, 1), Mirror(cell.Deflate(2.5)));
            }
        }

        context.DrawRectangle(new Pen(brush, 2), Mirror(shown));
    }

    private bool InMerged(int row, int column)
    {
        foreach (CellRange range in _visibleMerged)
        {
            if (row >= range.FirstRow && row <= range.LastRow && column >= range.FirstColumn && column <= range.LastColumn)
            {
                return true;
            }
        }

        return false;
    }

    private void GridLines(DrawingContext context, SheetViewerViewModel source, int firstRow, int lastRow, int firstColumn, int lastColumn, Rect clip)
    {
        double scale = Scale;
        Worksheet sheet = source.Sheet;
        for (int row = firstRow; row <= lastRow + 1; row++)
        {
            double y = Math.Round(Along(source.Rows, sheet.FrozenRows, row, VerticalOffset, HeaderHeight, scale)) - 0.5;
            context.DrawLine(GridLine, Mirror(new Point(clip.Left, y)), Mirror(new Point(clip.Right, y)));
        }

        for (int column = firstColumn; column <= lastColumn + 1; column++)
        {
            double x = Math.Round(Along(source.Columns, sheet.FrozenColumns, column, HorizontalOffset, _gutterWidth, scale)) - 0.5;
            context.DrawLine(GridLine, Mirror(new Point(x, clip.Top)), Mirror(new Point(x, clip.Bottom)));
        }
    }

    /// <summary>A merged range: its first cell's fill over the whole range (hiding the grid inside), then its text across it.</summary>
    private void Merged(DrawingContext context, SheetViewerViewModel source, CellRange range, int pass, Rect clip)
    {
        Rect rect = CellRect(source, range.FirstRow, range.FirstColumn, range.LastRow, range.LastColumn);
        bool found = source.TryGetCell(range.FirstRow, range.FirstColumn, out SheetCell cell);
        CellStyle style = source.Style(found ? cell.Style : 0);
        if (pass == 0)
        {
            context.FillRectangle(style.Fill is uint fill ? BrushFor(fill) : Paper, Mirror(rect.Deflate(new Thickness(0, 0, 1, 1))));
            return;
        }

        Borders(context, style, rect);
        if (found && cell.Kind != CellKind.Blank)
        {
            Text(context, source, cell, style, rect, rect.Intersect(clip), range.FirstRow);
        }
    }

    private void Fill(DrawingContext context, CellStyle style, Rect rect)
    {
        if (style.Fill is uint fill)
        {
            // Over the grid lines at its edges, as in a spreadsheet.
            context.FillRectangle(BrushFor(fill), Mirror(new Rect(rect.X - 0.5, rect.Y - 0.5, rect.Width + 0.5, rect.Height + 0.5)));
        }
    }

    private void Borders(DrawingContext context, CellStyle style, Rect rect)
    {
        CellBorders borders = style.Borders;
        if (borders == CellBorders.None)
        {
            return;
        }

        double left = Math.Round(rect.Left) - 0.5;
        double right = Math.Round(rect.Right) - 0.5;
        double top = Math.Round(rect.Top) - 0.5;
        double bottom = Math.Round(rect.Bottom) - 0.5;
        if ((borders & CellBorders.Top) != 0)
        {
            context.DrawLine(BorderLine, Mirror(new Point(left, top)), Mirror(new Point(right, top)));
        }

        if ((borders & CellBorders.Bottom) != 0)
        {
            context.DrawLine(BorderLine, Mirror(new Point(left, bottom)), Mirror(new Point(right, bottom)));
        }

        if ((borders & CellBorders.Start) != 0)
        {
            context.DrawLine(BorderLine, Mirror(new Point(left, top)), Mirror(new Point(left, bottom)));
        }

        if ((borders & CellBorders.End) != 0)
        {
            context.DrawLine(BorderLine, Mirror(new Point(right, top)), Mirror(new Point(right, bottom)));
        }
    }

    /// <summary>
    /// How far text at the start of its cell may run: over the empty cells after it, up to the next that holds a value.
    /// </summary>
    private Rect Overflow(SheetViewerViewModel source, ReadOnlySpan<SheetCell> cells, int at, Rect rect, Rect clip)
    {
        ref readonly SheetCell cell = ref cells[at];
        CellStyle style = source.Style(cell.Style);
        bool startAligned = style.Horizontal == CellAlignment.Start || style.Horizontal == CellAlignment.General && cell.Kind == CellKind.Text;
        if (!startAligned || style.Wrap)
        {
            return rect.Intersect(clip);
        }

        double end = clip.Right;
        for (int next = at + 1; next < cells.Length && cells[next].Row == cell.Row; next++)
        {
            if (cells[next].Kind != CellKind.Blank || InMerged(cells[next].Row, cells[next].Column))
            {
                end = Math.Min(end, CellRect(source, cell.Row, cells[next].Column, cell.Row, cells[next].Column).Left);
                break;
            }
        }

        return new Rect(rect.Left, rect.Top, Math.Max(rect.Width, end - rect.Left), rect.Height).Intersect(clip);
    }

    private void Text(DrawingContext context, SheetViewerViewModel source, in SheetCell cell, CellStyle style, Rect rect, Rect area, int row)
    {
        if (area.Width <= 0 || area.Height <= 0)
        {
            return;
        }

        long key = (long)row << 20 | (uint)cell.Column;
        if (!_texts.TryGetValue(key, out FormattedText? text))
        {
            if (_texts.Count >= MaxCached)
            {
                _texts.Clear();
            }

            text = Format(source, cell, style, rect.Width);
            _texts[key] = text;
        }

        double scale = Scale;
        double indent = style.Indent * 9 * scale;
        CellAlignment alignment = style.Horizontal != CellAlignment.General ? style.Horizontal
            : cell.Kind switch
            {
                CellKind.Number => CellAlignment.End,
                CellKind.Boolean or CellKind.Error => CellAlignment.Center,
                _ => CellAlignment.Start,
            };
        double x = style.Wrap ? rect.X + Padding
            : alignment switch
            {
                CellAlignment.End => rect.Right - Padding - indent - text.Width,
                CellAlignment.Center => rect.X + (rect.Width - text.Width) / 2,
                _ => rect.X + Padding + indent,
            };
        double y = style.Vertical switch
        {
            CellVerticalAlignment.Top => rect.Y + 1,
            CellVerticalAlignment.Center => rect.Y + (rect.Height - text.Height) / 2,
            _ => rect.Bottom - text.Height - 1,
        };
        if (!style.Wrap && cell.Kind != CellKind.Number && alignment == CellAlignment.Start)
        {
            y = Math.Max(y, rect.Y);
        }

        using DrawingContext.PushedState clipped = context.PushClip(Mirror(area));
        double drawX = source.Sheet.RightToLeft ? Bounds.Width - x - text.Width : x;
        context.DrawText(text, new Point(drawX, y));
    }

    private FormattedText Format(SheetViewerViewModel source, in SheetCell cell, CellStyle style, double cellWidth)
    {
        FormattedCell shown = source.Display(cell);
        double scale = Scale;
        double size = (style.FontSize > 0 ? style.FontSize : DefaultFontSize) * scale * FontFit();
        if ((style.Font & (RunStyle.Superscript | RunStyle.Subscript)) != 0)
        {
            size *= 0.75;
        }

        FontFamily family = (style.Font & RunStyle.Monospace) != 0 && MonospaceFontFamily is { } mono ? mono : FontFamily;
        var typeface = new Typeface(
            family,
            (style.Font & RunStyle.Italic) != 0 ? FontStyle.Italic : FontStyle.Normal,
            (style.Font & RunStyle.Bold) != 0 ? FontWeight.Bold : FontWeight.Normal);
        IBrush brush = (shown.Color ?? style.Color) is uint color ? BrushFor(color) : Ink;
        string value = shown.Text;
        var text = new FormattedText(value, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, size, brush);

        // A number that does not fit is not cut: the cell fills with #, as in a spreadsheet.
        double room = cellWidth - 2 * Padding - style.Indent * 9 * scale;
        if (cell.Kind == CellKind.Number && !style.Wrap && text.Width > room && value.Length > 0)
        {
            var hash = new FormattedText("#", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, size, brush);
            int count = Math.Max(0, (int)(room / Math.Max(1, hash.Width)));
            text = new FormattedText(new string('#', count), CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, size, brush);
        }

        if (style.Wrap)
        {
            text.MaxTextWidth = Math.Max(1, cellWidth - 2 * Padding);
            text.TextAlignment = style.Horizontal switch
            {
                CellAlignment.End => TextAlignment.Right,
                CellAlignment.Center => TextAlignment.Center,
                _ => TextAlignment.Left,
            };
        }

        TextDecorationCollection? decorations = (style.Font & (RunStyle.Underline | RunStyle.Strikethrough)) switch
        {
            RunStyle.Underline => TextDecorations.Underline,
            RunStyle.Strikethrough => TextDecorations.Strikethrough,
            RunStyle.Underline | RunStyle.Strikethrough => [.. TextDecorations.Underline, .. TextDecorations.Strikethrough],
            _ => null,
        };
        if (decorations is not null)
        {
            text.SetTextDecorations(decorations);
        }

        return text;
    }

    private void Headers(DrawingContext context, SheetViewerViewModel source, int firstRow, int lastRow, int firstColumn, int lastColumn)
    {
        double scale = Scale;
        Worksheet sheet = source.Sheet;
        double width = Bounds.Width;
        double height = Bounds.Height;
        context.FillRectangle(HeaderBackground, Mirror(new Rect(0, 0, width, HeaderHeight)));
        context.FillRectangle(HeaderBackground, Mirror(new Rect(0, 0, _gutterWidth, height)));
        var typeface = new Typeface(FontFamily);

        // Frozen lines first, each band clipped to its own part so the scrolling ones never run under the frozen.
        double frozenWidth = source.Columns.Start(sheet.FrozenColumns) * scale;
        double frozenHeight = source.Rows.Start(sheet.FrozenRows) * scale;
        ColumnHeaders(context, source, 0, sheet.FrozenColumns - 1, new Rect(_gutterWidth, 0, frozenWidth, HeaderHeight), typeface);
        ColumnHeaders(context, source, firstColumn, lastColumn, new Rect(_gutterWidth + frozenWidth, 0, Math.Max(0, width - _gutterWidth - frozenWidth), HeaderHeight), typeface);
        RowHeaders(context, source, 0, sheet.FrozenRows - 1, new Rect(0, HeaderHeight, _gutterWidth, frozenHeight), typeface);
        RowHeaders(context, source, firstRow, lastRow, new Rect(0, HeaderHeight + frozenHeight, _gutterWidth, Math.Max(0, height - HeaderHeight - frozenHeight)), typeface);
        context.DrawLine(HeaderLine, Mirror(new Point(0, HeaderHeight - 0.5)), Mirror(new Point(width, HeaderHeight - 0.5)));
        context.DrawLine(HeaderLine, Mirror(new Point(_gutterWidth - 0.5, 0)), Mirror(new Point(_gutterWidth - 0.5, height)));
    }

    private void ColumnHeaders(DrawingContext context, SheetViewerViewModel source, int first, int last, Rect band, Typeface typeface)
    {
        if (last < first || band.Width <= 0)
        {
            return;
        }

        using DrawingContext.PushedState clipped = context.PushClip(Mirror(band));
        for (int column = first; column <= last; column++)
        {
            if (source.Columns.Size(column) <= 0)
            {
                continue;
            }

            Rect cell = CellRect(source, 0, column, 0, column);
            var rect = new Rect(cell.X, 0, cell.Width, HeaderHeight);
            if (column >= source.Range.FirstColumn && column <= source.Range.LastColumn)
            {
                context.FillRectangle(HeaderSelected, Mirror(rect));
            }

            var label = new FormattedText(SheetViewerViewModel.ColumnName(column), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, HeaderFontSize, HeaderInk);
            Rect placed = Mirror(rect);
            context.DrawText(label, new Point(placed.X + (placed.Width - label.Width) / 2, (HeaderHeight - label.Height) / 2));
            double edge = Math.Round(rect.Right) - 0.5;
            context.DrawLine(HeaderLine, Mirror(new Point(edge, 4)), Mirror(new Point(edge, HeaderHeight - 4)));
        }
    }

    private void RowHeaders(DrawingContext context, SheetViewerViewModel source, int first, int last, Rect band, Typeface typeface)
    {
        if (last < first || band.Height <= 0)
        {
            return;
        }

        using DrawingContext.PushedState clipped = context.PushClip(Mirror(band));
        for (int row = first; row <= last; row++)
        {
            if (source.Rows.Size(row) <= 0)
            {
                continue;
            }

            Rect cell = CellRect(source, row, 0, row, 0);
            var rect = new Rect(0, cell.Y, _gutterWidth, cell.Height);
            if (row >= source.Range.FirstRow && row <= source.Range.LastRow)
            {
                context.FillRectangle(HeaderSelected, Mirror(rect));
            }

            var label = new FormattedText((row + 1).ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, HeaderFontSize, HeaderInk);
            Rect placed = Mirror(rect);
            context.DrawText(label, new Point(placed.X + (placed.Width - label.Width) / 2, rect.Y + (rect.Height - label.Height) / 2));
            double edge = Math.Round(rect.Bottom) - 0.5;
            context.DrawLine(HeaderLine, Mirror(new Point(4, edge)), Mirror(new Point(_gutterWidth - 4, edge)));
        }
    }

    /// <summary>
    /// How much to shrink the face so a digit is as wide as in the spreadsheet's default font: column widths are counted
    /// in those digits (7 pixels at 11 points), so with a wider face what fits there would turn to ###### here.
    /// </summary>
    private double FontFit()
    {
        if (_fontFit == 0)
        {
            var digits = new FormattedText("0123456789", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(FontFamily), DefaultFontSize * 96 / 72, Ink);
            double digit = digits.Width / 10;
            _fontFit = digit > 0 ? Math.Clamp(7 / digit, 0.7, 1) : 1;
        }

        return _fontFit;
    }

    private IBrush BrushFor(uint argb)
    {
        if (!_brushes.TryGetValue(argb, out IBrush? brush))
        {
            brush = new ImmutableSolidColorBrush(Color.FromUInt32(argb));
            _brushes[argb] = brush;
        }

        return brush;
    }
}

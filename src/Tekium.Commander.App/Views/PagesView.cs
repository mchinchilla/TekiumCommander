using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.App.Viewing;
using Tekium.Commander.Core.Search;

namespace Tekium.Commander.App.Views;

/// <summary>
/// Pages one under the other, drawing only those in view and asking for each at the pixel width it is shown at
/// (docs/adr/0037 §4). Fitted to the width at first; 100 % is the page's actual size (96 pixels per 72 points).
/// </summary>
internal sealed class PagesView : Control
{
    public static readonly StyledProperty<PageViewerViewModel?> SourceProperty =
        AvaloniaProperty.Register<PagesView, PageViewerViewModel?>(nameof(Source));

    public static readonly DirectProperty<PagesView, double> TopProperty =
        AvaloniaProperty.RegisterDirect<PagesView, double>(nameof(Top), v => v.Top, (v, value) => v.Top = value);

    public static readonly DirectProperty<PagesView, double> MaxTopProperty =
        AvaloniaProperty.RegisterDirect<PagesView, double>(nameof(MaxTop), v => v.MaxTop);

    public static readonly DirectProperty<PagesView, double> LeftProperty =
        AvaloniaProperty.RegisterDirect<PagesView, double>(nameof(Left), v => v.Left, (v, value) => v.Left = value);

    public static readonly DirectProperty<PagesView, double> MaxLeftProperty =
        AvaloniaProperty.RegisterDirect<PagesView, double>(nameof(MaxLeft), v => v.MaxLeft);

    public static readonly DirectProperty<PagesView, double> ViewportHeightProperty =
        AvaloniaProperty.RegisterDirect<PagesView, double>(nameof(ViewportHeight), v => v.ViewportHeight);

    public static readonly DirectProperty<PagesView, double> ViewportWidthProperty =
        AvaloniaProperty.RegisterDirect<PagesView, double>(nameof(ViewportWidth), v => v.ViewportWidth);

    public static readonly DirectProperty<PagesView, double> ZoomProperty =
        AvaloniaProperty.RegisterDirect<PagesView, double>(nameof(Zoom), v => v.Zoom);

    public static readonly DirectProperty<PagesView, int> CurrentPageProperty =
        AvaloniaProperty.RegisterDirect<PagesView, int>(nameof(CurrentPage), v => v.CurrentPage);

    /// <summary>For the horizontal scroll bar: shown only when there is somewhere to scroll.</summary>
    public static readonly Avalonia.Data.Converters.IValueConverter IsPositive =
        new Avalonia.Data.Converters.FuncValueConverter<double, bool>(value => value >= 1);

    /// <summary>Device-independent pixels per point at 100 %.</summary>
    private const double PixelsPerPoint = 96.0 / 72;

    /// <summary>Space between pages and around them.</summary>
    private const double Gap = 12;

    private const double LineStep = 48;

    private static readonly double[] Steps = [0.1, 0.25, 0.5, 2.0 / 3, 0.75, 1, 1.25, 1.5, 2, 3, 4, 6, 8];

    private static readonly IBrush Paper = Brushes.White;
    private static readonly IPen Edge = new Pen(new SolidColorBrush(Color.FromArgb(60, 0, 0, 0)), 1);

    /// <summary>Each page's top, at the current zoom; one more entry for the end of the last.</summary>
    private double[] _tops = [0];
    private bool _fitWidth = true;
    private double _zoom = 1;
    private double _top;
    private double _maxTop;
    private double _left;
    private double _maxLeft;
    private double _viewportHeight;
    private double _viewportWidth;
    private int _currentPage;

    /// <summary>The match a search found (docs/adr/0061): marked over its page.</summary>
    public static readonly StyledProperty<PageFound?> FoundProperty =
        AvaloniaProperty.Register<PagesView, PageFound?>(nameof(Found));

    /// <summary>What marks the match: drawn over the page's text, so translucent.</summary>
    public static readonly StyledProperty<IBrush?> MarkBrushProperty =
        AvaloniaProperty.Register<PagesView, IBrush?>(nameof(MarkBrush));

    /// <summary>What is selected (docs/adr/0068): marked over its pages.</summary>
    public static readonly StyledProperty<PageSelection?> SelectionProperty =
        AvaloniaProperty.Register<PagesView, PageSelection?>(nameof(Selection));

    /// <summary>What marks the selection: drawn over the page's text, so translucent.</summary>
    public static readonly StyledProperty<IBrush?> SelectionBrushProperty =
        AvaloniaProperty.Register<PagesView, IBrush?>(nameof(SelectionBrush));

    /// <summary>How often the view scrolls while a drag is held past its edge.</summary>
    private static readonly TimeSpan DragScrollInterval = TimeSpan.FromMilliseconds(50);

    private static readonly Cursor OverText = new(StandardCursorType.Ibeam);

    private readonly DispatcherTimer _dragScroll;
    private bool _dragging;
    private Point _dragAt;

    /// <summary>A press, and where the drag went after it, not answered yet: the text of their page is being read.</summary>
    private PagePress? _press;
    private PagePoint? _draggedTo;

    static PagesView()
    {
        AffectsRender<PagesView>(SourceProperty, FoundProperty, MarkBrushProperty, SelectionProperty, SelectionBrushProperty);
        FocusableProperty.OverrideDefaultValue<PagesView>(true);
        ClipToBoundsProperty.OverrideDefaultValue<PagesView>(true);
    }

    public PagesView()
    {
        _dragScroll = new DispatcherTimer { Interval = DragScrollInterval };
        _dragScroll.Tick += (_, _) => DragScroll();
    }

    public PageSelection? Selection
    {
        get => GetValue(SelectionProperty);
        set => SetValue(SelectionProperty, value);
    }

    public IBrush? SelectionBrush
    {
        get => GetValue(SelectionBrushProperty);
        set => SetValue(SelectionBrushProperty, value);
    }

    public PageFound? Found
    {
        get => GetValue(FoundProperty);
        set => SetValue(FoundProperty, value);
    }

    public IBrush? MarkBrush
    {
        get => GetValue(MarkBrushProperty);
        set => SetValue(MarkBrushProperty, value);
    }

    public PageViewerViewModel? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    /// <summary>How far down the column of pages the view starts.</summary>
    public double Top
    {
        get => _top;
        set
        {
            if (SetAndRaise(TopProperty, ref _top, Math.Clamp(value, 0, _maxTop)))
            {
                UpdateCurrentPage();
                InvalidateVisual();
            }
        }
    }

    public double MaxTop
    {
        get => _maxTop;
        private set => SetAndRaise(MaxTopProperty, ref _maxTop, value);
    }

    /// <summary>How far right the view starts, when the pages are wider than it.</summary>
    public double Left
    {
        get => _left;
        set
        {
            if (SetAndRaise(LeftProperty, ref _left, Math.Clamp(value, 0, _maxLeft)))
            {
                InvalidateVisual();
            }
        }
    }

    public double MaxLeft
    {
        get => _maxLeft;
        private set => SetAndRaise(MaxLeftProperty, ref _maxLeft, value);
    }

    public double ViewportHeight
    {
        get => _viewportHeight;
        private set => SetAndRaise(ViewportHeightProperty, ref _viewportHeight, value);
    }

    public double ViewportWidth
    {
        get => _viewportWidth;
        private set => SetAndRaise(ViewportWidthProperty, ref _viewportWidth, value);
    }

    /// <summary>The zoom shown, fitted or chosen, as a fraction of the actual size.</summary>
    public double Zoom
    {
        get => _zoom;
        private set => SetAndRaise(ZoomProperty, ref _zoom, value);
    }

    /// <summary>The page at the middle of the view, from 0.</summary>
    public int CurrentPage
    {
        get => _currentPage;
        private set => SetAndRaise(CurrentPageProperty, ref _currentPage, value);
    }

    public bool IsFittedToWidth => _fitWidth;

    public void ScrollLines(int lines) => Top += lines * LineStep;

    public void ScrollColumns(int columns) => Left += columns * LineStep;

    /// <summary>To the start of page <paramref name="page"/>, from 0.</summary>
    public void GoToPage(int page)
    {
        page = Math.Clamp(page, 0, Math.Max(0, _tops.Length - 2));
        Top = SlotStart(page);
    }

    public void NextPage() => GoToPage(CurrentPage + 1);

    public void PreviousPage()
    {
        // From the middle of a page, back to its own start first.
        GoToPage(Top > SlotStart(CurrentPage) + 1 ? CurrentPage : CurrentPage - 1);
    }

    public void ScrollToStart() => Top = 0;

    public void ScrollToEnd() => Top = _maxTop;

    public void ZoomIn() => Choose(Next(Zoom, up: true));

    public void ZoomOut() => Choose(Next(Zoom, up: false));

    public void ActualSize() => Choose(1);

    public void FitWidth()
    {
        _fitWidth = true;
        Relayout(Bounds.Size);
    }

    public override void Render(DrawingContext context)
    {
        // Avalonia gives the pointer only where something is drawn: beside and between the pages too (docs/adr/0068).
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (Source is not { } source || _tops.Length < 2)
        {
            return;
        }

        double scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        (int first, int last) = VisibleRange();
        using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.HighQuality }))
        {
            for (int i = first; i <= last; i++)
            {
                Rect page = PageRect(source.Pages[i], i);
                context.FillRectangle(Paper, page);
                if (source.PageAt(i, (int)Math.Ceiling(page.Width * scaling)) is { } drawn)
                {
                    context.DrawImage(drawn.Bitmap, new Rect(drawn.Bitmap.Size), page);
                }

                if (SelectionBrush is { } selected)
                {
                    foreach (PageTextBox box in source.MarksOn(i))
                    {
                        context.FillRectangle(selected, OnPage(page, box));
                    }
                }

                if (Found is { } found && found.Page == i && MarkBrush is { } mark)
                {
                    foreach (PageTextBox box in found.Boxes)
                    {
                        context.FillRectangle(mark, OnPage(page, box));
                    }
                }

                context.DrawRectangle(null, Edge, page);
            }
        }

        source.Forget(first, last);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SourceProperty)
        {
            if (change.OldValue is PageViewerViewModel old)
            {
                old.PageArrived -= OnPageArrived;
                old.TextArrived -= OnTextArrived;
                EndDrag();
                _press = null;
                _draggedTo = null;
            }

            if (change.NewValue is PageViewerViewModel source)
            {
                source.PageArrived += OnPageArrived;
                source.TextArrived += OnTextArrived;
            }

            Relayout(Bounds.Size);
        }
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Size arranged = base.ArrangeOverride(finalSize);
        Relayout(finalSize);
        return arranged;
    }

    /// <summary>A click starts a selection, two take the word, three the line; Shift takes the one there is up to here.</summary>
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        if (Source is not { CanFind: true } source || _tops.Length < 2 || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        Point point = e.GetPosition(this);
        e.Handled = true;
        _press = new PagePress(PointAt(source, point), e.ClickCount, e.KeyModifiers.HasFlag(KeyModifiers.Shift));
        _draggedTo = null;
        if (e.ClickCount == 1)
        {
            _dragging = true;
            _dragAt = point;
            e.Pointer.Capture(this);
        }

        Answer();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (Source is not { CanFind: true } source || _tops.Length < 2)
        {
            return;
        }

        Point point = e.GetPosition(this);
        if (!_dragging)
        {
            // The page's text is asked for here, before the first click needs it.
            PagePoint over = PointAt(source, point);
            Cursor = source.MapAt(over.Page) is { } map && map.IsOverText(over.X, over.Y) ? OverText : null;
            return;
        }

        _dragAt = point;
        _draggedTo = PointAt(source, point);
        _dragScroll.IsEnabled = !new Rect(Bounds.Size).Contains(point);
        e.Handled = true;
        Answer();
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
        if (e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta)
        {
            if (e.Delta.Y > 0)
            {
                ZoomIn();
            }
            else if (e.Delta.Y < 0)
            {
                ZoomOut();
            }
        }
        else
        {
            Top -= e.Delta.Y * LineStep;
            Left -= e.Delta.X * LineStep;
        }

        e.Handled = true;
        base.OnPointerWheelChanged(e);
    }

    private void OnPageArrived(object? sender, EventArgs e) => InvalidateVisual();

    private void OnTextArrived(object? sender, EventArgs e)
    {
        Answer();
        InvalidateVisual();
    }

    private void EndDrag()
    {
        _dragging = false;
        _dragScroll.Stop();
    }

    /// <summary>
    /// Takes the press and the drag to the selection, as far as the text of their pages is read; what is left waits for
    /// it, even once the button is up.
    /// </summary>
    private void Answer()
    {
        if (Source is not { } source)
        {
            return;
        }

        if (_press is { } press)
        {
            if (!source.TryPlaceAt(press.At, out PagePlace place))
            {
                return;
            }

            _press = null;
            if (press.Clicks > 1 && source.MapAt(press.At.Page) is { } map)
            {
                TextMatch taken = press.Clicks == 2 ? map.WordAt(press.At.X, press.At.Y) : map.LineAt(press.At.X, press.At.Y);
                source.Select(place with { Index = taken.Start }, place with { Index = taken.Start + taken.Length });
            }
            else if (press.Extends)
            {
                source.ExtendSelection(place);
            }
            else
            {
                source.Select(place, place);
            }
        }

        if (_draggedTo is { } point && source.TryPlaceAt(point, out PagePlace end))
        {
            _draggedTo = null;
            source.ExtendSelection(end);
        }
    }

    /// <summary>One step towards where the drag is held, faster the farther it is, and the selection follows.</summary>
    private void DragScroll()
    {
        if (!_dragging || Source is not { } source)
        {
            EndDrag();
            return;
        }

        Top += _dragAt.Y < 0 ? _dragAt.Y : Math.Max(0, _dragAt.Y - Bounds.Height);
        Left += _dragAt.X < 0 ? _dragAt.X : Math.Max(0, _dragAt.X - Bounds.Width);
        _draggedTo = PointAt(source, _dragAt);
        Answer();
    }

    /// <summary>
    /// A point of the view on its page, held within the view's height: a drag past it goes by what is on screen. Between
    /// two pages it is below the one above.
    /// </summary>
    private PagePoint PointAt(PageViewerViewModel source, Point point)
    {
        double y = Math.Clamp(point.Y, 0, Math.Max(0, Bounds.Height - 1));
        int index = PageAtOffset(Top + y);
        Rect page = PageRect(source.Pages[index], index);
        double scale = Zoom * PixelsPerPoint;
        return new PagePoint(index, (float)((point.X - page.X) / scale), (float)((y - page.Y) / scale));
    }

    /// <summary>Where a character is drawn, just inside its left edge and halfway down: what tests click on. Its page's text must be read.</summary>
    internal Point PointOf(PagePlace place)
    {
        PageTextBox box = Source!.MapAt(place.Page)!.BoxesOf(place.Index, place.Index + 1)[0];
        Rect drawn = OnPage(PageRect(Source.Pages[place.Page], place.Page), box);
        return new Point(drawn.X + (drawn.Width / 8), drawn.Center.Y);
    }

    private void Choose(double zoom)
    {
        _fitWidth = false;
        Zoom = zoom;
        Relayout(Bounds.Size);
    }

    /// <summary>Page tops and scroll ranges for the view's size and the zoom, keeping the current page in place.</summary>
    private void Relayout(Size view)
    {
        if (Source is not { } source || view.Width <= 0 || view.Height <= 0)
        {
            return;
        }

        IReadOnlyList<PageSize> pages = source.Pages;
        double widest = 0;
        for (int i = 0; i < pages.Count; i++)
        {
            widest = Math.Max(widest, pages[i].Width);
        }

        if (_fitWidth)
        {
            Zoom = Math.Max(0.05, (view.Width - (2 * Gap)) / (widest * PixelsPerPoint));
        }

        // Where the view is, as a page and a fraction of it, so a new zoom does not lose the place.
        int anchorPage = Math.Min(CurrentPage, pages.Count - 1);
        double anchorFraction = _tops.Length == pages.Count + 1
            ? Math.Clamp((_top - SlotStart(anchorPage)) / Math.Max(1, _tops[anchorPage + 1] - _tops[anchorPage]), 0, 1)
            : 0;

        double scale = Zoom * PixelsPerPoint;
        var tops = new double[pages.Count + 1];
        double y = Gap;
        for (int i = 0; i < pages.Count; i++)
        {
            tops[i] = y;
            y += (pages[i].Height * scale) + Gap;
        }

        tops[^1] = y;
        _tops = tops;
        ViewportHeight = view.Height;
        ViewportWidth = view.Width;
        MaxTop = Math.Max(0, y - view.Height);
        double overflow = (widest * scale) + (2 * Gap) - view.Width;
        MaxLeft = overflow >= 1 ? overflow : 0;   // a fitted width is exact only to rounding
        _top = -1;   // force the change through
        Top = SlotStart(anchorPage) + (anchorFraction * (tops[anchorPage + 1] - tops[anchorPage]));
        Left = _left;
        InvalidateVisual();
    }

    /// <summary>
    /// Scrolls so <paramref name="box"/>, in points on page <paramref name="index"/>, shows: a third of the way down when
    /// it was out of view, and sideways only when the pages are wider than the view and it is off to a side.
    /// </summary>
    public void Reveal(int index, PageTextBox box)
    {
        if (Source is not { } source || index < 0 || index >= source.Pages.Count || _tops.Length < 2)
        {
            return;
        }

        Rect page = PageRect(source.Pages[index], index);
        Rect mark = OnPage(page, box);
        if (mark.Top < 0 || mark.Bottom > Bounds.Height)
        {
            Top += mark.Top - (Bounds.Height / 3);
        }

        if (mark.Left < 0 || mark.Right > Bounds.Width)
        {
            Left += mark.Left - (Bounds.Width / 3);
        }
    }

    /// <summary><paramref name="box"/>, in points on a page, where it is in the view with the page drawn at <paramref name="page"/>.</summary>
    private Rect OnPage(Rect page, PageTextBox box)
    {
        double scale = Zoom * PixelsPerPoint;
        return new Rect(page.X + (box.Left * scale), page.Y + (box.Top * scale), (box.Right - box.Left) * scale, (box.Bottom - box.Top) * scale);
    }

    /// <summary>Where page <paramref name="index"/>'s slot starts: the gap above it, so the page shows with its margin.</summary>
    private double SlotStart(int index) => _tops[index] - Gap;

    private Rect PageRect(PageSize size, int index)
    {
        double scale = Zoom * PixelsPerPoint;
        double width = size.Width * scale;
        double height = size.Height * scale;
        double contentWidth = Math.Max(Bounds.Width, (MaxLeft > 0 ? Bounds.Width + MaxLeft : Bounds.Width));
        double x = ((contentWidth - width) / 2) - Left;
        return new Rect(x, _tops[index] - Top, width, height);
    }

    private (int First, int Last) VisibleRange()
    {
        int first = PageAtOffset(Top);
        int last = PageAtOffset(Top + Bounds.Height);
        return (first, last);
    }

    /// <summary>The page whose slot (page and the gap after it) holds <paramref name="offset"/>.</summary>
    private int PageAtOffset(double offset)
    {
        int index = Array.BinarySearch(_tops, 0, _tops.Length - 1, offset);
        index = index >= 0 ? index : Math.Max(0, ~index - 1);
        return Math.Min(index, _tops.Length - 2);
    }

    private void UpdateCurrentPage()
    {
        if (_tops.Length >= 2)
        {
            CurrentPage = PageAtOffset(Top + (Bounds.Height / 2));
        }
    }

    private static double Next(double zoom, bool up)
    {
        if (up)
        {
            foreach (double step in Steps)
            {
                if (step > zoom * 1.001)
                {
                    return step;
                }
            }

            return Steps[^1];
        }

        for (int i = Steps.Length - 1; i >= 0; i--)
        {
            if (Steps[i] < zoom * 0.999)
            {
                return Steps[i];
            }
        }

        return Steps[0];
    }
}

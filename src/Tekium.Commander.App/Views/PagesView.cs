using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.App.Viewing;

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

    static PagesView()
    {
        AffectsRender<PagesView>(SourceProperty, FoundProperty, MarkBrushProperty);
        FocusableProperty.OverrideDefaultValue<PagesView>(true);
        ClipToBoundsProperty.OverrideDefaultValue<PagesView>(true);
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
            }

            if (change.NewValue is PageViewerViewModel source)
            {
                source.PageArrived += OnPageArrived;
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

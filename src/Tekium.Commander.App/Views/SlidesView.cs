using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.App.Viewing;
using Tekium.Commander.Core.Search;
using Tekium.Commander.Core.Viewing;

namespace Tekium.Commander.App.Views;

/// <summary>
/// Slides one under the other (docs/adr/0040 §4), each drawn from a recording built when it comes into view and
/// dropped, with its pictures, when it leaves. Fitted to the view at first, one whole slide at a time; 100 % is the
/// slide's actual size (96 pixels per 72 points).
/// </summary>
internal sealed class SlidesView : Control
{
    public static readonly StyledProperty<SlideViewerViewModel?> SourceProperty =
        AvaloniaProperty.Register<SlidesView, SlideViewerViewModel?>(nameof(Source));

    public static readonly DirectProperty<SlidesView, double> TopProperty =
        AvaloniaProperty.RegisterDirect<SlidesView, double>(nameof(Top), v => v.Top, (v, value) => v.Top = value);

    public static readonly DirectProperty<SlidesView, double> MaxTopProperty =
        AvaloniaProperty.RegisterDirect<SlidesView, double>(nameof(MaxTop), v => v.MaxTop);

    public static readonly DirectProperty<SlidesView, double> LeftProperty =
        AvaloniaProperty.RegisterDirect<SlidesView, double>(nameof(Left), v => v.Left, (v, value) => v.Left = value);

    public static readonly DirectProperty<SlidesView, double> MaxLeftProperty =
        AvaloniaProperty.RegisterDirect<SlidesView, double>(nameof(MaxLeft), v => v.MaxLeft);

    public static readonly DirectProperty<SlidesView, double> ViewportHeightProperty =
        AvaloniaProperty.RegisterDirect<SlidesView, double>(nameof(ViewportHeight), v => v.ViewportHeight);

    public static readonly DirectProperty<SlidesView, double> ViewportWidthProperty =
        AvaloniaProperty.RegisterDirect<SlidesView, double>(nameof(ViewportWidth), v => v.ViewportWidth);

    public static readonly DirectProperty<SlidesView, double> ZoomProperty =
        AvaloniaProperty.RegisterDirect<SlidesView, double>(nameof(Zoom), v => v.Zoom);

    public static readonly DirectProperty<SlidesView, int> CurrentSlideProperty =
        AvaloniaProperty.RegisterDirect<SlidesView, int>(nameof(CurrentSlide), v => v.CurrentSlide);

    /// <summary>Device-independent pixels per point at 100 %.</summary>
    private const double PixelsPerPoint = 96.0 / 72;

    /// <summary>Space between slides and around them.</summary>
    private const double Gap = 12;

    private const double LineStep = 48;

    /// <summary>Slides kept recorded past the ones in view, on each side: the next one is ready when it scrolls in.</summary>
    private const int Ahead = 1;

    private static readonly double[] Steps = [0.1, 0.25, 0.5, 2.0 / 3, 0.75, 1, 1.25, 1.5, 2, 3, 4, 6, 8];

    private static readonly IPen Edge = new Pen(new SolidColorBrush(Color.FromArgb(60, 0, 0, 0)), 1);

    private readonly Dictionary<int, SlideDrawing> _drawings = [];
    private readonly List<int> _dropped = [];

    /// <summary>Each slide's height and the gap after it, at the current zoom.</summary>
    private double _slot;
    private bool _fit = true;
    private double _zoom = 1;
    private double _top;
    private double _maxTop;
    private double _left;
    private double _maxLeft;
    private double _viewportHeight;
    private double _viewportWidth;
    private int _currentSlide;

    /// <summary>The match a search found (docs/adr/0061): marked over its slide.</summary>
    public static readonly StyledProperty<SlideFound?> FoundProperty =
        AvaloniaProperty.Register<SlidesView, SlideFound?>(nameof(Found));

    /// <summary>What marks the match: drawn over the text, so translucent.</summary>
    public static readonly StyledProperty<IBrush?> MarkBrushProperty =
        AvaloniaProperty.Register<SlidesView, IBrush?>(nameof(MarkBrush));

    /// <summary>What is selected (docs/adr/0068).</summary>
    public static readonly StyledProperty<DocumentSelection?> SelectionProperty =
        AvaloniaProperty.Register<SlidesView, DocumentSelection?>(nameof(Selection));

    /// <summary>What marks the text selected: drawn over it, so translucent.</summary>
    public static readonly StyledProperty<IBrush?> SelectionBrushProperty =
        AvaloniaProperty.Register<SlidesView, IBrush?>(nameof(SelectionBrush));

    /// <summary>How often the view scrolls while a drag is held past its edge.</summary>
    private static readonly TimeSpan DragScrollInterval = TimeSpan.FromMilliseconds(50);

    private static readonly Cursor OverText = new(StandardCursorType.Ibeam);

    private readonly DispatcherTimer _dragScroll;
    private bool _dragging;
    private Point _dragAt;

    static SlidesView()
    {
        AffectsRender<SlidesView>(FoundProperty, MarkBrushProperty, SelectionProperty, SelectionBrushProperty);
        FocusableProperty.OverrideDefaultValue<SlidesView>(true);
        ClipToBoundsProperty.OverrideDefaultValue<SlidesView>(true);
    }

    public SlidesView()
    {
        _dragScroll = new DispatcherTimer { Interval = DragScrollInterval };
        _dragScroll.Tick += (_, _) => DragScroll();
    }

    public DocumentSelection? Selection
    {
        get => GetValue(SelectionProperty);
        set => SetValue(SelectionProperty, value);
    }

    public IBrush? SelectionBrush
    {
        get => GetValue(SelectionBrushProperty);
        set => SetValue(SelectionBrushProperty, value);
    }

    public SlideFound? Found
    {
        get => GetValue(FoundProperty);
        set => SetValue(FoundProperty, value);
    }

    public IBrush? MarkBrush
    {
        get => GetValue(MarkBrushProperty);
        set => SetValue(MarkBrushProperty, value);
    }

    public SlideViewerViewModel? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    /// <summary>How far down the column of slides the view starts.</summary>
    public double Top
    {
        get => _top;
        set
        {
            if (SetAndRaise(TopProperty, ref _top, Math.Clamp(value, 0, _maxTop)))
            {
                UpdateCurrentSlide();
                UpdateDrawings();
                InvalidateVisual();
            }
        }
    }

    public double MaxTop
    {
        get => _maxTop;
        private set => SetAndRaise(MaxTopProperty, ref _maxTop, value);
    }

    /// <summary>How far right the view starts, when the slides are wider than it.</summary>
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

    /// <summary>The slide at the middle of the view, from 0.</summary>
    public int CurrentSlide
    {
        get => _currentSlide;
        private set => SetAndRaise(CurrentSlideProperty, ref _currentSlide, value);
    }

    /// <summary>How many slides are recorded now; for tests.</summary>
    internal int Recorded => _drawings.Count;

    /// <summary>Where slide <paramref name="index"/> is drawn in the view; for tests.</summary>
    internal Rect SlideBounds(int index) => SlideRect(index);

    public void ScrollLines(int lines) => Top += lines * LineStep;

    public void ScrollColumns(int columns) => Left += columns * LineStep;

    /// <summary>To the start of slide <paramref name="slide"/>, from 0.</summary>
    public void GoToSlide(int slide)
    {
        int count = Source?.Presentation.Slides.Count ?? 0;
        Top = SlotStart(Math.Clamp(slide, 0, Math.Max(0, count - 1)));
    }

    public void NextSlide() => GoToSlide(CurrentSlide + 1);

    public void PreviousSlide()
    {
        // From the middle of a slide, back to its own start first.
        GoToSlide(Top > SlotStart(CurrentSlide) + 1 ? CurrentSlide : CurrentSlide - 1);
    }

    public void ScrollToStart() => Top = 0;

    public void ScrollToEnd() => Top = _maxTop;

    public void ZoomIn() => Choose(Next(Zoom, up: true));

    public void ZoomOut() => Choose(Next(Zoom, up: false));

    public void ActualSize() => Choose(1);

    public void Fit()
    {
        _fit = true;
        Relayout(Bounds.Size);
    }

    public override void Render(DrawingContext context)
    {
        // Avalonia gives the pointer only where something is drawn: beside and between the slides too (docs/adr/0068).
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (Source is not { } source || source.Presentation.Slides.Count == 0)
        {
            return;
        }

        (int first, int last) = VisibleRange();
        double scale = Zoom * PixelsPerPoint;
        using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = Avalonia.Media.Imaging.BitmapInterpolationMode.HighQuality }))
        {
            for (int i = first; i <= last; i++)
            {
                Rect slide = SlideRect(i);
                context.FillRectangle(Brushes.White, slide);
                if (_drawings.TryGetValue(i, out SlideDrawing? drawing))
                {
                    using (context.PushClip(slide))
                    using (context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(slide.X, slide.Y)))
                    {
                        drawing.Drawing.Draw(context);
                        DrawSelection(context, source, i, drawing);
                        if (Found is { Text: { } matched } found && found.Slide == i && MarkBrush is { } mark)
                        {
                            drawing.DrawMark(context, matched, found.Paragraph, found.Start, found.Length, mark);
                        }
                    }
                }

                context.DrawRectangle(null, Edge, slide);
            }
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SourceProperty)
        {
            EndDrag();
            DropDrawings(keepFrom: 0, keepTo: -1);
            Relayout(Bounds.Size);
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        EndDrag();
        DropDrawings(keepFrom: 0, keepTo: -1);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Size arranged = base.ArrangeOverride(finalSize);
        Relayout(finalSize);
        return arranged;
    }

    /// <summary>A click starts a selection, two take the word, three the paragraph; Shift takes the one there is up to here.</summary>
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        if (Source is not { } source || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        Point point = e.GetPosition(this);
        if (PlaceAt(source, point, out TextMatch word, out int length, out _) is not { } place)
        {
            return;   // no text in the whole presentation
        }

        e.Handled = true;
        if (e.ClickCount == 2 && length > 0)
        {
            source.Select(place with { Index = word.Start }, place with { Index = word.Start + word.Length });
            return;
        }

        if (e.ClickCount > 2 && length > 0)
        {
            source.Select(place with { Index = 0 }, place with { Index = length });
            return;
        }

        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            source.ExtendSelection(place);
        }
        else
        {
            source.Select(place, place);
        }

        _dragging = true;
        _dragAt = point;
        e.Pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (Source is not { } source)
        {
            return;
        }

        Point point = e.GetPosition(this);
        if (!_dragging)
        {
            PlaceAt(source, point, out _, out _, out bool over);
            Cursor = over ? OverText : null;
            return;
        }

        _dragAt = point;
        _dragScroll.IsEnabled = !new Rect(Bounds.Size).Contains(point);
        e.Handled = true;
        ExtendToDrag(source);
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

    /// <summary>Where a character is drawn, just inside the side it starts on and halfway down: what tests click on.</summary>
    internal Point PointOf(int slide, SlideText text, int paragraph, int index)
    {
        PlacedText placed = _drawings[slide].Texts.Single(one => ReferenceEquals(one.Text, text));
        Rect box = placed.Layout.BoundsOf(paragraph, index);
        Point inSlide = new Point(box.X + 0.5, box.Center.Y) * placed.ToSlide;
        return SlideRect(slide).Position + (inSlide * (Zoom * PixelsPerPoint));
    }

    /// <summary>The selection's part on one slide, in its points.</summary>
    private void DrawSelection(DrawingContext context, SlideViewerViewModel source, int slide, SlideDrawing drawing)
    {
        if (Selection is not { IsEmpty: false } selection || SelectionBrush is not { } brush)
        {
            return;
        }

        foreach (PlacedText placed in drawing.Texts)
        {
            if (!source.Texts.TryFind(slide, placed.Text, out int item, out int first))
            {
                continue;
            }

            using (context.PushTransform(placed.ToSlide))
            {
                for (int p = 0; p < placed.Text.Paragraphs.Count; p++)
                {
                    int length = DocumentItem.TextOf(placed.Text.Paragraphs[p]).Length;
                    if (selection.TryRange(item, first + p, length, out int start, out int end) && end > start)
                    {
                        placed.Layout.DrawMark(context, p, start, end - start, brush);
                    }
                }
            }
        }
    }

    /// <summary>
    /// The place in the slides' text nearest to a point, held within the view's height: a drag past it goes by what is
    /// on screen. Between two slides, and on one without text, it is the end of the text above.
    /// </summary>
    /// <param name="source">The presentation.</param>
    /// <param name="point">In this view; it may be outside it, while dragging.</param>
    /// <param name="word">The word there; nothing at the end of the text above.</param>
    /// <param name="length">How long its paragraph is; 0 at the end of the text above.</param>
    /// <param name="over">Whether the point is on a text, not just near it.</param>
    /// <returns>Null when no slide has text.</returns>
    private DocumentPlace? PlaceAt(SlideViewerViewModel source, Point point, out TextMatch word, out int length, out bool over)
    {
        word = default;
        length = 0;
        over = false;
        if (source.Texts.Items.Count == 0 || _slot <= 0)
        {
            return null;
        }

        point = point.WithY(Math.Clamp(point.Y, 0, Math.Max(0, Bounds.Height - 1)));
        (int first, int last) = VisibleRange();
        int slide = Math.Clamp((int)Math.Floor((point.Y + Top - Gap) / _slot), first, last);
        Rect bounds = SlideRect(slide);
        if (point.Y >= bounds.Bottom || !_drawings.TryGetValue(slide, out SlideDrawing? drawing))
        {
            return source.Texts.EndOf(slide);
        }

        Point inSlide = (point - bounds.Position) / (Zoom * PixelsPerPoint);
        (double Box, double Text) nearest = (double.MaxValue, double.MaxValue);
        PlacedText chosen = default;
        Point inside = default;
        int item = -1;
        int number = 0;
        foreach (PlacedText placed in drawing.Texts)
        {
            if (!source.Texts.TryFind(slide, placed.Text, out int row, out int paragraphs) || !placed.ToSlide.TryInvert(out Matrix toBox))
            {
                continue;
            }

            // The closest box; where several overlap, the closest text; and at last the one painted on top.
            Point local = inSlide * toBox;
            double toText = Away(placed.Layout.Area, local);
            (double Box, double Text) away = (Math.Min(Away(placed.Layout.Box, local), toText), toText);
            if (away.CompareTo(nearest) <= 0)
            {
                nearest = away;
                chosen = placed;
                inside = local;
                item = row;
                number = paragraphs;
            }
        }

        if (item < 0)
        {
            return source.Texts.EndOf(slide);
        }

        over = nearest.Text == 0;
        int index = chosen.Layout.CaretAt(inside, out int paragraph, out int character);
        string text = DocumentItem.TextOf(chosen.Text.Paragraphs[paragraph]);
        length = text.Length;
        word = length > 0 ? TextWords.At(text, character) : default;
        return new DocumentPlace(item, number + paragraph, index);
    }

    /// <summary>How far a point is from a rectangle; 0 inside it.</summary>
    private static double Away(Rect area, Point point)
    {
        double across = DocumentBlockView.Away(area.Left, area.Right, point.X);
        double down = DocumentBlockView.Away(area.Top, area.Bottom, point.Y);
        return Math.Sqrt((across * across) + (down * down));
    }

    private void ExtendToDrag(SlideViewerViewModel source)
    {
        if (PlaceAt(source, _dragAt, out _, out _, out _) is { } place)
        {
            source.ExtendSelection(place);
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
        ExtendToDrag(source);
    }

    private void EndDrag()
    {
        _dragging = false;
        _dragScroll.Stop();
    }

    private void Choose(double zoom)
    {
        _fit = false;
        Zoom = zoom;
        Relayout(Bounds.Size);
    }

    /// <summary>The scroll ranges for the view's size and the zoom, keeping the current slide in place.</summary>
    private void Relayout(Size view)
    {
        if (Source is not { } source || view.Width <= 0 || view.Height <= 0)
        {
            return;
        }

        Presentation presentation = source.Presentation;
        if (_fit)
        {
            double across = (view.Width - (2 * Gap)) / (presentation.Width * PixelsPerPoint);
            double down = (view.Height - (2 * Gap)) / (presentation.Height * PixelsPerPoint);
            Zoom = Math.Max(0.05, Math.Min(across, down));
        }

        // Where the view is, as a slide and a fraction of it, so a new zoom does not lose the place.
        int anchor = CurrentSlide;
        double oldSlot = _slot;
        double fraction = oldSlot > 0 ? Math.Clamp((_top - (anchor * oldSlot)) / oldSlot, 0, 1) : 0;

        double scale = Zoom * PixelsPerPoint;
        _slot = (presentation.Height * scale) + Gap;
        double total = Gap + (presentation.Slides.Count * _slot);
        ViewportHeight = view.Height;
        ViewportWidth = view.Width;
        MaxTop = Math.Max(0, total - view.Height);
        double overflow = (presentation.Width * scale) + (2 * Gap) - view.Width;
        MaxLeft = overflow >= 1 ? overflow : 0;
        _top = -1;   // force the change through
        Top = (anchor * _slot) + (fraction * _slot);
        Left = _left;
        InvalidateVisual();
    }

    /// <summary>Where slide <paramref name="index"/>'s slot starts: the gap above it, so the slide shows with its margin.</summary>
    private double SlotStart(int index) => index * _slot;

    private Rect SlideRect(int index)
    {
        Presentation presentation = Source!.Presentation;
        double scale = Zoom * PixelsPerPoint;
        double width = presentation.Width * scale;
        double height = presentation.Height * scale;
        double contentWidth = ViewportWidth + MaxLeft;
        double x = ((contentWidth - width) / 2) - Left;
        return new Rect(x, Gap + (index * _slot) - Top, width, height);
    }

    private (int First, int Last) VisibleRange()
    {
        int count = Source?.Presentation.Slides.Count ?? 0;
        if (count == 0 || _slot <= 0)
        {
            return (0, -1);
        }

        int first = Math.Clamp((int)(Top / _slot), 0, count - 1);
        int last = Math.Clamp((int)((Top + ViewportHeight) / _slot), 0, count - 1);
        return (first, last);
    }

    private void UpdateCurrentSlide()
    {
        int count = Source?.Presentation.Slides.Count ?? 0;
        if (count > 0 && _slot > 0)
        {
            CurrentSlide = Math.Clamp((int)((Top + (ViewportHeight / 2)) / _slot), 0, count - 1);
        }
    }

    /// <summary>Records the slides in view and the next ones, and drops the rest with their pictures.</summary>
    private void UpdateDrawings()
    {
        if (Source is not { } source || ViewportHeight <= 0)
        {
            return;
        }

        (int first, int last) = VisibleRange();
        if (last < first)
        {
            return;
        }

        int keepFrom = Math.Max(0, first - Ahead);
        int keepTo = Math.Min(source.Presentation.Slides.Count - 1, last + Ahead);
        DropDrawings(keepFrom, keepTo);
        Presentation presentation = source.Presentation;
        FontFamily mono = Application.Current?.TryGetResource("TcMonoFont", null, out object? font) == true && font is FontFamily family ? family : FontFamily.Default;
        for (int i = keepFrom; i <= keepTo; i++)
        {
            if (!_drawings.ContainsKey(i))
            {
                _drawings[i] = new SlideDrawing(presentation.Slides[i], presentation.Width, presentation.Height, source.Pictures, source.Strings, mono, InvalidateVisual);
            }
        }
    }

    private void DropDrawings(int keepFrom, int keepTo)
    {
        _dropped.Clear();
        foreach (int index in _drawings.Keys)
        {
            if (index < keepFrom || index > keepTo)
            {
                _dropped.Add(index);
            }
        }

        foreach (int index in _dropped)
        {
            _drawings[index].Dispose();
            _drawings.Remove(index);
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

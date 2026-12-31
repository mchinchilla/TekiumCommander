using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Tekium.Commander.App.Viewing;
using Tekium.Commander.Core.Search;
using Tekium.Commander.Core.Viewing;

namespace Tekium.Commander.App.Views;

/// <summary>A viewer of formatted text (docs/adr/0038 §4). Closing it lets go of the pictures it decoded.</summary>
internal sealed partial class RichTextViewerWindow : Window
{
    /// <summary>The zoom steps of + and −, as fractions of the document's size.</summary>
    internal static readonly double[] ZoomSteps = [0.5, 0.67, 0.75, 0.9, 1, 1.1, 1.25, 1.5, 1.75, 2, 2.5, 3];

    /// <summary>A sheet of letter paper, 8.5 in, at 100 %; the text reflows within it, or within the window if narrower.</summary>
    private const double SheetWidth = 816;

    /// <summary>The page's margins at 100 %, one inch; less on a narrow window.</summary>
    private const double SheetMargin = 96;

    /// <summary>How often the view scrolls while a drag is held past its edge.</summary>
    private static readonly TimeSpan DragScrollInterval = TimeSpan.FromMilliseconds(50);

    private readonly RichTextViewerViewModel? _viewModel;
    private readonly DispatcherTimer _dragScroll = new() { Interval = DragScrollInterval };
    private bool _dragging;
    private Point _dragAt;

    /// <summary>Required by the XAML compiler and the previewer.</summary>
    public RichTextViewerWindow() => InitializeComponent();

    /// <param name="viewModel">The document to show; the window closes it when it closes.</param>
    public RichTextViewerWindow(RichTextViewerViewModel viewModel)
        : this()
    {
        _viewModel = viewModel;
        DataContext = viewModel;
        DocumentBlockView.SetPictures(Sheet, viewModel.Pictures);
        viewModel.CloseRequested += OnCloseRequested;
        ApplyZoom(1);
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        Scroller.SizeChanged += (_, _) => LayOutSheet();
        Scroller.ScrollChanged += (_, _) => viewModel.ViewTop = FirstShown();
        viewModel.PropertyChanged += OnViewModelChanged;
        viewModel.FoundShown += OnFoundShown;
        Bar.Dismissed += (_, _) => Scroller.Focus();
        Opened += (_, _) => Scroller.Focus();
        Closed += OnClosed;
        _dragScroll.Tick += (_, _) => DragScroll();
        // Bubbling: a press on a scroll bar is the bar's, and never gets here.
        Scroller.AddHandler(PointerPressedEvent, OnPagePressed);
        Scroller.AddHandler(PointerMovedEvent, OnPageMoved);
        Scroller.AddHandler(PointerReleasedEvent, (_, _) => EndDrag());
        Scroller.AddHandler(PointerCaptureLostEvent, (_, _) => EndDrag());
        Scroller.ContextMenu = new ViewerMenu(viewModel.Strings, () => _ = CopyAsync(), () => viewModel.Selection is { IsEmpty: false }, viewModel.SelectAll);
    }

    /// <summary>Puts the text selected on the clipboard; with none, the clipboard stays as it was.</summary>
    internal async Task CopyAsync()
    {
        if (_viewModel is not null && await _viewModel.CopyAsync() is { } text && Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(text);
            await clipboard.FlushAsync();   // on Windows it is lost with the app otherwise
        }
    }

    /// <summary>A click starts a selection, two take the word, three the paragraph; Shift takes the one there is up to here.</summary>
    private void OnPagePressed(object? sender, PointerPressedEventArgs e)
    {
        Scroller.Focus();
        if (_viewModel is not { } viewModel || !e.GetCurrentPoint(Scroller).Properties.IsLeftButtonPressed)
        {
            return;
        }

        Point point = e.GetPosition(Scroller);
        if (PlaceAt(point, out DocumentTextBlock? text, out int character) is not { } place)
        {
            return;   // nothing but pictures on screen
        }

        e.Handled = true;
        if (e.ClickCount == 2)
        {
            TextMatch word = TextWords.At(text!.Whole, character);
            viewModel.Select(place with { Index = word.Start }, place with { Index = word.Start + word.Length });
            return;
        }

        if (e.ClickCount > 2)
        {
            viewModel.Select(place with { Index = 0 }, place with { Index = text!.Whole.Length });
            return;
        }

        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            viewModel.ExtendSelection(place);
        }
        else
        {
            viewModel.Select(place, place);
        }

        _dragging = true;
        _dragAt = point;
        e.Pointer.Capture(Scroller);
    }

    private void OnPageMoved(object? sender, PointerEventArgs e)
    {
        if (!_dragging)
        {
            return;
        }

        _dragAt = e.GetPosition(Scroller);
        _dragScroll.IsEnabled = _dragAt.Y < 0 || _dragAt.Y > Scroller.Viewport.Height;
        e.Handled = true;
        ExtendToDrag();
    }

    private void ExtendToDrag()
    {
        if (PlaceAt(_dragAt, out _, out _) is { } place)
        {
            _viewModel?.ExtendSelection(place);
        }
    }

    /// <summary>One step towards where the drag is held, faster the farther it is, and the selection follows.</summary>
    private void DragScroll()
    {
        double past = _dragAt.Y < 0 ? _dragAt.Y : Math.Max(0, _dragAt.Y - Scroller.Viewport.Height);
        Scroller.Offset = Scroller.Offset.WithY(Math.Clamp(Scroller.Offset.Y + past, 0, Math.Max(0, Scroller.Extent.Height - Scroller.Viewport.Height)));
        Scroller.UpdateLayout();   // the rows that came into view, before asking which one is there
        ExtendToDrag();
    }

    private void EndDrag()
    {
        _dragging = false;
        _dragScroll.Stop();
    }

    /// <summary>
    /// The place in the text nearest to a point, held within what is on screen: the row of the view at its height, or
    /// the closest one with text. Null when there is none.
    /// </summary>
    private DocumentPlace? PlaceAt(Point point, out DocumentTextBlock? text, out int character)
    {
        text = null;
        character = 0;
        point = point.WithY(Math.Clamp(point.Y, 0, Math.Max(0, Scroller.Viewport.Height - 1)));
        foreach (Control container in Sheet.GetRealizedContainers().OrderBy(container => HeightAway(container, point)))
        {
            DocumentBlockView? view = container.GetVisualDescendants().OfType<DocumentBlockView>().FirstOrDefault();
            if (view?.Item is { } item
                && Scroller.TranslatePoint(point, view) is { } local
                && view.TextAt(local) is { } nearest
                && Scroller.TranslatePoint(point, nearest) is { } at)
            {
                text = nearest;
                return new DocumentPlace(item.Index, nearest.Number, nearest.CaretAt(at, out character));
            }
        }

        return null;
    }

    /// <summary>How far up or down a row of the view is from a point of the scroller; 0 at its height.</summary>
    private double HeightAway(Control container, Point point) =>
        Scroller.TranslatePoint(point, container) is { } inside
            ? DocumentBlockView.Away(0, container.Bounds.Height, inside.Y)
            : double.MaxValue;

    /// <summary>The view's zoom: 1 is the document's own size.</summary>
    public double Zoom { get; private set; } = 1;

    public void ZoomIn() => ApplyZoom(NextStep(Zoom, up: true));

    public void ZoomOut() => ApplyZoom(NextStep(Zoom, up: false));

    public void ActualSize() => ApplyZoom(1);

    internal static double NextStep(double zoom, bool up)
    {
        if (up)
        {
            foreach (double step in ZoomSteps)
            {
                if (step > zoom + 0.001)
                {
                    return step;
                }
            }

            return ZoomSteps[^1];
        }

        for (int i = ZoomSteps.Length - 1; i >= 0; i--)
        {
            if (ZoomSteps[i] < zoom - 0.001)
            {
                return ZoomSteps[i];
            }
        }

        return ZoomSteps[0];
    }

    private void ApplyZoom(double zoom)
    {
        Zoom = zoom;
        DocumentBlockView.SetZoom(Sheet, zoom);
        LayOutSheet();
        _viewModel?.ShowZoom(zoom);
    }

    /// <summary>The sheet's width and margins for the zoom and the window: the same on both sides, so direction does not matter.</summary>
    private void LayOutSheet()
    {
        double available = Math.Max(0, Scroller.Bounds.Width - 24);
        double width = SheetWidth * Zoom;
        double margin = Math.Min(SheetMargin * Zoom, Math.Max(12, available * 0.06));
        Sheet.MaxWidth = width;
        Sheet.Padding = new Thickness(margin, 72 * Zoom * 0.75);
    }

    private void OnCloseRequested(object? sender, EventArgs e) => Close();

    private void OnViewModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RichTextViewerViewModel.Found))
        {
            DocumentBlockView.SetFound(Sheet, _viewModel?.Found);
        }
        else if (e.PropertyName == nameof(RichTextViewerViewModel.Selection))
        {
            DocumentBlockView.SetSelection(Sheet, _viewModel?.Selection);
        }
    }

    /// <summary>Scrolls to the match: its row of the view first, then the paragraph inside that row.</summary>
    private void OnFoundShown(object? sender, EventArgs e)
    {
        if (_viewModel?.Found is not { } found)
        {
            return;
        }

        Sheet.ScrollIntoView(found.ItemIndex);
        Sheet.UpdateLayout();
        if (Sheet.ContainerFromIndex(found.ItemIndex) is { } container
            && container.GetVisualDescendants().OfType<DocumentBlockView>().FirstOrDefault() is { Matched: { } paragraph })
        {
            paragraph.BringIntoView();
        }
    }

    /// <summary>The first row of the view that shows on screen, at least in part.</summary>
    private int FirstShown()
    {
        int first = int.MaxValue;
        foreach (Control container in Sheet.GetRealizedContainers())
        {
            if (container.TranslatePoint(new Point(0, container.Bounds.Height), Scroller) is { Y: > 0 })
            {
                first = Math.Min(first, Sheet.IndexFromContainer(container));
            }
        }

        return first == int.MaxValue ? 0 : first;
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        EndDrag();
        if (_viewModel is not null)
        {
            _viewModel.CloseRequested -= OnCloseRequested;
            _viewModel.PropertyChanged -= OnViewModelChanged;
            _viewModel.FoundShown -= OnFoundShown;
            DataContext = null;
            _ = _viewModel.CloseAsync();
        }
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (Bar.TakeKey(e))
        {
            return;   // the find bar's: its own keys, and whatever is typed in its box, + and − included
        }

        bool plain = e.KeyModifiers is KeyModifiers.None or KeyModifiers.Shift;
        bool zoomModifiers = plain || e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta;

        // + and − by the character they type: where they sit depends on the keyboard layout.
        if (zoomModifiers && e.KeySymbol is "+" or "-")
        {
            if (e.KeySymbol == "+")
            {
                ZoomIn();
            }
            else
            {
                ZoomOut();
            }

            e.Handled = true;
            return;
        }

        bool command = e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta;
        switch (e.Key)
        {
            case Key.C when command:
                _ = CopyAsync();
                break;
            case Key.A when command:
                _viewModel?.SelectAll();
                break;
            case Key.Escape or Key.F3 or Key.F10 when e.KeyModifiers == KeyModifiers.None:
                Close();
                break;
            case Key.OemPlus or Key.Add when zoomModifiers:
                ZoomIn();
                break;
            case Key.OemMinus or Key.Subtract when zoomModifiers:
                ZoomOut();
                break;
            case Key.D0 or Key.NumPad0 or Key.D1 or Key.NumPad1 when plain:
                ActualSize();
                break;
            case Key.Down when plain:
                Scroller.LineDown();
                break;
            case Key.Up when plain:
                Scroller.LineUp();
                break;
            case Key.PageDown or Key.Space when plain:
                Scroller.PageDown();
                break;
            case Key.PageUp when plain:
                Scroller.PageUp();
                break;
            case Key.Home when plain:
                Scroller.ScrollToHome();
                break;
            case Key.End when plain:
                Scroller.ScrollToEnd();
                break;
            default:
                return;
        }

        e.Handled = true;
    }
}

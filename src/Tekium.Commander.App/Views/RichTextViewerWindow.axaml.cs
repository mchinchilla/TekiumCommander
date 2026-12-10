using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Tekium.Commander.App.Viewing;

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

    private readonly RichTextViewerViewModel? _viewModel;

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
    }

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

        switch (e.Key)
        {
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

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Tekium.Commander.App.Viewing;

namespace Tekium.Commander.App.Views;

/// <summary>A viewer of a presentation's slides (docs/adr/0040 §4). Closing it lets go of the pictures it decoded.</summary>
internal sealed partial class SlideViewerWindow : Window
{
    private readonly SlideViewerViewModel? _viewModel;

    /// <summary>Required by the XAML compiler and the previewer.</summary>
    public SlideViewerWindow() => InitializeComponent();

    /// <param name="viewModel">The presentation to show; the window closes it when it closes.</param>
    public SlideViewerWindow(SlideViewerViewModel viewModel)
        : this()
    {
        _viewModel = viewModel;
        DataContext = viewModel;
        viewModel.CloseRequested += OnCloseRequested;
        Slides.PropertyChanged += OnSlidesChanged;
        viewModel.ShowZoom(Slides.Zoom);
        KeyDown += OnKeyDown;
        Opened += (_, _) => Slides.Focus();
        Closed += OnClosed;
    }

    private void OnSlidesChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == SlidesView.ZoomProperty)
        {
            _viewModel?.ShowZoom(Slides.Zoom);
        }
        else if (e.Property == SlidesView.CurrentSlideProperty)
        {
            _viewModel?.ShowPosition(Slides.CurrentSlide);
        }
    }

    private void OnCloseRequested(object? sender, EventArgs e) => Close();

    private void OnClosed(object? sender, EventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.CloseRequested -= OnCloseRequested;
            Slides.PropertyChanged -= OnSlidesChanged;
            Slides.Source = null;   // lets go of the slides' pictures before the decoder is disposed
            _ = _viewModel.CloseAsync();
            DataContext = null;
        }
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        bool plain = e.KeyModifiers is KeyModifiers.None or KeyModifiers.Shift;
        bool zoomModifiers = plain || e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta;

        // + and − by the character they type: where they sit depends on the keyboard layout.
        if (zoomModifiers && e.KeySymbol is "+" or "-")
        {
            if (e.KeySymbol == "+")
            {
                Slides.ZoomIn();
            }
            else
            {
                Slides.ZoomOut();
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
                Slides.ZoomIn();
                break;
            case Key.OemMinus or Key.Subtract when zoomModifiers:
                Slides.ZoomOut();
                break;
            case Key.D0 or Key.NumPad0 when plain:
                Slides.Fit();
                break;
            case Key.D1 or Key.NumPad1 when plain:
                Slides.ActualSize();
                break;
            case Key.Down:
                Slides.ScrollLines(1);
                break;
            case Key.Up:
                Slides.ScrollLines(-1);
                break;
            case Key.Right:
                Slides.ScrollColumns(1);
                break;
            case Key.Left:
                Slides.ScrollColumns(-1);
                break;
            case Key.PageDown or Key.Space:
                Slides.NextSlide();
                break;
            case Key.PageUp:
                Slides.PreviousSlide();
                break;
            case Key.Home:
                Slides.ScrollToStart();
                break;
            case Key.End:
                Slides.ScrollToEnd();
                break;
            default:
                return;
        }

        e.Handled = true;
    }
}

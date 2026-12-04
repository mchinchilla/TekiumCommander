using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Tekium.Commander.App.Viewing;

namespace Tekium.Commander.App.Views;

/// <summary>A viewer of a document's pages (docs/adr/0037 §4). Closing it lets go of the document.</summary>
internal sealed partial class PageViewerWindow : Window
{
    private readonly PageViewerViewModel? _viewModel;

    /// <summary>Required by the XAML compiler and the previewer.</summary>
    public PageViewerWindow() => InitializeComponent();

    /// <param name="viewModel">The document to show; the window closes it when it closes.</param>
    public PageViewerWindow(PageViewerViewModel viewModel)
        : this()
    {
        _viewModel = viewModel;
        DataContext = viewModel;
        viewModel.CloseRequested += OnCloseRequested;
        Pages.PropertyChanged += OnPagesChanged;
        viewModel.ShowZoom(Pages.Zoom);
        KeyDown += OnKeyDown;
        Opened += (_, _) => Pages.Focus();
        Closed += OnClosed;
    }

    private void OnPagesChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == PagesView.ZoomProperty)
        {
            _viewModel?.ShowZoom(Pages.Zoom);
        }
        else if (e.Property == PagesView.CurrentPageProperty)
        {
            _viewModel?.ShowPosition(Pages.CurrentPage);
        }
    }

    private void OnCloseRequested(object? sender, EventArgs e) => Close();

    private void OnClosed(object? sender, EventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.CloseRequested -= OnCloseRequested;
            Pages.PropertyChanged -= OnPagesChanged;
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
                Pages.ZoomIn();
            }
            else
            {
                Pages.ZoomOut();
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
                Pages.ZoomIn();
                break;
            case Key.OemMinus or Key.Subtract when zoomModifiers:
                Pages.ZoomOut();
                break;
            case Key.D0 or Key.NumPad0 when plain:
                Pages.FitWidth();
                break;
            case Key.D1 or Key.NumPad1 when plain:
                Pages.ActualSize();
                break;
            case Key.Down:
                Pages.ScrollLines(1);
                break;
            case Key.Up:
                Pages.ScrollLines(-1);
                break;
            case Key.Right:
                Pages.ScrollColumns(1);
                break;
            case Key.Left:
                Pages.ScrollColumns(-1);
                break;
            case Key.PageDown or Key.Space:
                Pages.NextPage();
                break;
            case Key.PageUp:
                Pages.PreviousPage();
                break;
            case Key.Home:
                Pages.ScrollToStart();
                break;
            case Key.End:
                Pages.ScrollToEnd();
                break;
            default:
                return;
        }

        e.Handled = true;
    }
}

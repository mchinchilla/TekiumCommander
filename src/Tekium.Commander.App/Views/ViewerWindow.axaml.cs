using Avalonia.Controls;
using Avalonia.Input;
using Tekium.Commander.App.Viewing;

namespace Tekium.Commander.App.Views;

/// <summary>A viewer of one file (docs/adr/0035 §6). Closing it lets go of the file.</summary>
internal sealed partial class ViewerWindow : Window
{
    private readonly TextViewerViewModel? _viewModel;

    /// <summary>Required by the XAML compiler and the previewer.</summary>
    public ViewerWindow() => InitializeComponent();

    /// <param name="viewModel">The file to show; the window closes it when it closes.</param>
    public ViewerWindow(TextViewerViewModel viewModel)
        : this()
    {
        _viewModel = viewModel;
        DataContext = viewModel;
        viewModel.CloseRequested += OnCloseRequested;
        KeyDown += OnKeyDown;
        Opened += (_, _) => Lines.Focus();
        Bar.Dismissed += (_, _) => Lines.Focus();
        Closed += OnClosed;
    }

    private void OnCloseRequested(object? sender, EventArgs e) => Close();

    private void OnClosed(object? sender, EventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.CloseRequested -= OnCloseRequested;
            _ = _viewModel.CloseAsync();
            DataContext = null;
        }
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (Bar.TakeKey(e))
        {
            return;   // the find bar's: its own keys, and whatever is typed in its box
        }

        bool control = e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta or KeyModifiers.Alt;
        switch (e.Key)
        {
            case Key.Escape or Key.F3 or Key.F10 when e.KeyModifiers == KeyModifiers.None:
                Close();
                break;
            case Key.Down:
                Lines.ScrollLines(1);
                break;
            case Key.Up:
                Lines.ScrollLines(-1);
                break;
            case Key.PageDown or Key.Space:
                Lines.ScrollPages(1);
                break;
            case Key.PageUp:
                Lines.ScrollPages(-1);
                break;
            case Key.Home:
                Lines.ScrollToStart();
                break;
            case Key.End:
                Lines.ScrollToEnd();
                break;
            case Key.Right:
                Lines.ScrollColumns(control ? 16 : 1);
                break;
            case Key.Left:
                Lines.ScrollColumns(control ? -16 : -1);
                break;
            default:
                return;
        }

        e.Handled = true;
    }
}

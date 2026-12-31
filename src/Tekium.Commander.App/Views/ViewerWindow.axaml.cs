using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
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
        Lines.ContextMenu = new ViewerMenu(viewModel.Strings, () => _ = CopyAsync(), () => viewModel.Selection is { IsEmpty: false }, viewModel.SelectAll);
    }

    /// <summary>Puts what is selected on the clipboard; with nothing selected, the clipboard stays as it was.</summary>
    internal async Task CopyAsync()
    {
        if (_viewModel is not null && await _viewModel.CopyAsync() is { } text && Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(text);
            await clipboard.FlushAsync();   // on Windows it is lost with the app otherwise
        }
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

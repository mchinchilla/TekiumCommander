using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Tekium.Commander.App.Viewing;

namespace Tekium.Commander.App.Views;

/// <summary>Two text files side by side (docs/adr/0064). Closing it lets go of both.</summary>
internal sealed partial class DiffViewerWindow : Window
{
    private readonly DiffViewerViewModel? _viewModel;

    /// <summary>Required by the XAML compiler and the previewer.</summary>
    public DiffViewerWindow() => InitializeComponent();

    /// <param name="viewModel">The files to show; the window closes it when it closes.</param>
    public DiffViewerWindow(DiffViewerViewModel viewModel)
        : this()
    {
        _viewModel = viewModel;
        DataContext = viewModel;
        viewModel.CloseRequested += OnCloseRequested;
        KeyDown += OnKeyDown;
        Opened += (_, _) => Lines.Focus();
        Closed += OnClosed;
        Lines.ContextMenu = new ViewerMenu(viewModel.Strings, () => _ = CopyAsync(), () => viewModel.SelectedSide is not null, viewModel.SelectAll);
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
        bool control = e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta;
        switch (e.Key)
        {
            case Key.C when control:
                _ = CopyAsync();
                break;
            case Key.A when control:
                _viewModel?.SelectAll();
                break;
            case Key.Escape or Key.F10 when e.KeyModifiers == KeyModifiers.None:
                Close();
                break;
            case Key.F8 when e.KeyModifiers == KeyModifiers.None:
            case Key.Down when e.KeyModifiers == KeyModifiers.Alt:
                _viewModel?.NextChange();
                break;
            case Key.F8 when e.KeyModifiers == KeyModifiers.Shift:
            case Key.Up when e.KeyModifiers == KeyModifiers.Alt:
                _viewModel?.PreviousChange();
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

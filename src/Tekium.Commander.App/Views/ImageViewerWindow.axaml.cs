using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Tekium.Commander.App.Viewing;

namespace Tekium.Commander.App.Views;

/// <summary>A viewer of one image (docs/adr/0036 §4). Closing it lets go of the decoded pixels.</summary>
internal sealed partial class ImageViewerWindow : Window
{
    private readonly ImageViewerViewModel? _viewModel;

    /// <summary>Required by the XAML compiler and the previewer.</summary>
    public ImageViewerWindow() => InitializeComponent();

    /// <param name="viewModel">The image to show; the window closes it when it closes.</param>
    public ImageViewerWindow(ImageViewerViewModel viewModel)
        : this()
    {
        _viewModel = viewModel;
        DataContext = viewModel;
        viewModel.CloseRequested += OnCloseRequested;
        Surface.PropertyChanged += OnSurfaceChanged;
        viewModel.ShowZoom(Surface.Zoom);   // the surface says only when it changes
        KeyDown += OnKeyDown;
        Opened += (_, _) => Surface.Focus();
        Closed += OnClosed;
        Surface.ContextMenu = new ViewerMenu(viewModel.Strings, () => _ = CopyAsync(), () => viewModel.Image is not null, selectAll: null);
    }

    /// <summary>Puts the whole image on the clipboard, upright; with none shown, the clipboard stays as it was.</summary>
    internal async Task CopyAsync()
    {
        // The clipboard's from here on, never disposed here: it may be asked for the pixels long after.
#pragma warning disable CA2000
        if (Clipboard is { } clipboard && Surface.UprightCopy() is { } image)
#pragma warning restore CA2000
        {
            await clipboard.SetBitmapAsync(image);
            await clipboard.FlushAsync();   // on Windows it is lost with the app otherwise
        }
    }

    private void OnSurfaceChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == ImageSurface.ZoomProperty)
        {
            _viewModel?.ShowZoom(Surface.Zoom);
        }
    }

    private void OnCloseRequested(object? sender, EventArgs e) => Close();

    private void OnClosed(object? sender, EventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.CloseRequested -= OnCloseRequested;
            Surface.PropertyChanged -= OnSurfaceChanged;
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
                Surface.ZoomIn();
            }
            else
            {
                Surface.ZoomOut();
            }

            e.Handled = true;
            return;
        }

        switch (e.Key)
        {
            case Key.Escape or Key.F3 or Key.F10 when e.KeyModifiers == KeyModifiers.None:
                Close();
                break;
            case Key.C when e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta:
                _ = CopyAsync();
                break;
            case Key.OemPlus or Key.Add when zoomModifiers:
                Surface.ZoomIn();
                break;
            case Key.OemMinus or Key.Subtract when zoomModifiers:
                Surface.ZoomOut();
                break;
            case Key.D0 or Key.NumPad0 when plain:
                Surface.Fit();
                break;
            case Key.D1 or Key.NumPad1 when plain:
                Surface.ActualSize();
                break;
            case Key.Right:
                Surface.Pan(1, 0);
                break;
            case Key.Left:
                Surface.Pan(-1, 0);
                break;
            case Key.Down:
                Surface.Pan(0, 1);
                break;
            case Key.Up:
                Surface.Pan(0, -1);
                break;
            default:
                return;
        }

        e.Handled = true;
    }
}

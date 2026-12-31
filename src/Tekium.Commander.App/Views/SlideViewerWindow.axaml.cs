using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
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
        viewModel.FoundShown += OnFoundShown;
        viewModel.PropertyChanged += OnViewModelChanged;
        Bar.Dismissed += (_, _) => Slides.Focus();
        Opened += (_, _) => Slides.Focus();
        Closed += OnClosed;
        Slides.ContextMenu = new ViewerMenu(viewModel.Strings, () => _ = CopyAsync(), () => viewModel.Selection is { IsEmpty: false }, viewModel.SelectAll);
    }

    /// <summary>Puts the slides' text selected on the clipboard; with none, the clipboard stays as it was.</summary>
    internal async Task CopyAsync()
    {
        if (_viewModel is not null && await _viewModel.CopyAsync() is { } text && Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(text);
            await clipboard.FlushAsync();   // on Windows it is lost with the app otherwise
        }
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

    /// <summary>To the slide of the match, unless it is already the one in view.</summary>
    private void OnFoundShown(object? sender, EventArgs e)
    {
        if (_viewModel?.Found is { } found && found.Slide != Slides.CurrentSlide)
        {
            Slides.GoToSlide(found.Slide);
        }

        MarkNotes();
    }

    private void OnViewModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SlideViewerViewModel.Found) or nameof(SlideViewerViewModel.NotesText))
        {
            MarkNotes();
        }
    }

    /// <summary>A match in the notes of the slide shown is selected there, in the find colour; any other is not.</summary>
    private void MarkNotes()
    {
        if (_viewModel?.NotesMatch() is { } match)
        {
            Notes.SelectionStart = match.Start;
            Notes.SelectionEnd = match.End;
        }
        else
        {
            Notes.ClearSelection();
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.CloseRequested -= OnCloseRequested;
            _viewModel.FoundShown -= OnFoundShown;
            _viewModel.PropertyChanged -= OnViewModelChanged;
            Slides.PropertyChanged -= OnSlidesChanged;
            Slides.Source = null;   // lets go of the slides' pictures before the decoder is disposed
            _ = _viewModel.CloseAsync();
            DataContext = null;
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
                Slides.ZoomIn();
            }
            else
            {
                Slides.ZoomOut();
            }

            e.Handled = true;
            return;
        }

        bool command = e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta;
        switch (e.Key)
        {
            // With the keyboard in the notes these are the notes', which take them first.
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

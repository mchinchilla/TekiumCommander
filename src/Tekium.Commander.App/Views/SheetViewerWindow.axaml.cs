using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Tekium.Commander.App.Viewing;

namespace Tekium.Commander.App.Views;

/// <summary>A viewer of a workbook (docs/adr/0039 §5). It holds nothing of the plugin that read it.</summary>
internal sealed partial class SheetViewerWindow : Window
{
    private readonly SheetViewerViewModel? _viewModel;

    /// <summary>Required by the XAML compiler and the previewer.</summary>
    public SheetViewerWindow() => InitializeComponent();

    /// <param name="viewModel">The workbook to show; the window closes it when it closes.</param>
    public SheetViewerWindow(SheetViewerViewModel viewModel)
        : this()
    {
        _viewModel = viewModel;
        DataContext = viewModel;
        viewModel.CloseRequested += OnCloseRequested;
        ApplyZoom(1);
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        viewModel.FoundShown += OnFoundShown;
        Bar.Dismissed += (_, _) => Grid.Focus();
        Opened += (_, _) => Grid.Focus();
        Closed += OnClosed;
    }

    /// <summary>The view's zoom: 1 is the sheet's own size.</summary>
    public double Zoom { get; private set; } = 1;

    public void ZoomIn() => ApplyZoom(RichTextViewerWindow.NextStep(Zoom, up: true));

    public void ZoomOut() => ApplyZoom(RichTextViewerWindow.NextStep(Zoom, up: false));

    private void ApplyZoom(double zoom)
    {
        Zoom = zoom;
        Grid.Zoom = zoom;
        Grid.BringSelectionIntoView();
        _viewModel?.ShowZoom(zoom);
    }

    private void OnCloseRequested(object? sender, EventArgs e) => Close();

    /// <summary>A search selected a cell, maybe on another sheet: the grid scrolls to it once that sheet is laid out.</summary>
    private void OnFoundShown(object? sender, EventArgs e)
    {
        Grid.UpdateLayout();
        Grid.BringSelectionIntoView();
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.CloseRequested -= OnCloseRequested;
            _viewModel.FoundShown -= OnFoundShown;
            DataContext = null;
            _ = _viewModel.CloseAsync();
        }
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (_viewModel is not { } viewer || Bar.TakeKey(e))
        {
            return;   // the find bar's keys, and whatever is typed in its box: + and −, Ctrl+C and the arrows included
        }

        bool plain = e.KeyModifiers is KeyModifiers.None or KeyModifiers.Shift;
        bool command = e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta;
        bool zoomModifiers = plain || command;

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

        // The arrows follow the sheet as drawn: in a right-to-left sheet, Right goes back towards column A.
        int forward = viewer.Sheet.RightToLeft ? -1 : 1;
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
            case Key.D0 or Key.NumPad0 when zoomModifiers:
                ApplyZoom(1);
                break;
            case Key.PageDown when command:
                SwitchSheet(viewer, 1);
                break;
            case Key.PageUp when command:
                SwitchSheet(viewer, -1);
                break;
            case Key.C when command:
                _ = Clipboard?.SetTextAsync(viewer.CopyText());
                break;
            case Key.Down when plain:
                viewer.Move(1, 0);
                break;
            case Key.Up when plain:
                viewer.Move(-1, 0);
                break;
            case Key.Right when plain:
                viewer.Move(0, forward);
                break;
            case Key.Left when plain:
                viewer.Move(0, -forward);
                break;
            case Key.Tab when e.KeyModifiers == KeyModifiers.None:
                viewer.Move(0, 1);
                break;
            case Key.Tab when e.KeyModifiers == KeyModifiers.Shift:
                viewer.Move(0, -1);
                break;
            case Key.PageDown when plain:
                viewer.Move(Grid.PageRows, 0);
                break;
            case Key.PageUp when plain:
                viewer.Move(-Grid.PageRows, 0);
                break;
            case Key.Home when command:
                viewer.Select(0, 0);
                break;
            case Key.End when command:
                viewer.SelectLast();
                break;
            case Key.Home when plain:
                viewer.Select(viewer.SelectedRow, 0);
                break;
            default:
                return;
        }

        Grid.BringSelectionIntoView();
        e.Handled = true;
    }

    private static void SwitchSheet(SheetViewerViewModel viewer, int by)
    {
        int next = viewer.SelectedSheet + by;
        if (next >= 0 && next < viewer.Sheets.Count)
        {
            viewer.SelectedSheet = next;
        }
    }
}

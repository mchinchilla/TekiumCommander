using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Tekium.Commander.App.ViewModels;

namespace Tekium.Commander.App.Views;

/// <summary>
/// The mouse on the strips of tabs: a click shows one, a middle click or its × closes it (docs/adr/0041); dragging one
/// reorders its side, and a double click on the free part opens another (docs/adr/0067).
/// </summary>
internal sealed partial class MainWindow
{
    private PanelViewModel? _pressedTab;
    private Point _tabPressedAt;
    private Button? _draggedTab;

    /// <summary>The container of the tab that shows where the dragged one would go, and the class that says on which of its edges.</summary>
    private (Control Tab, string Edge)? _tabDropMark;

    private void WireTabs()
    {
        foreach (ItemsControl strip in (ReadOnlySpan<ItemsControl>)[LeftTabStrip, RightTabStrip])
        {
            strip.AddHandler(Button.ClickEvent, OnTabClick);
            strip.AddHandler(PointerPressedEvent, OnTabPressed, RoutingStrategies.Tunnel);
            strip.AddHandler(PointerMovedEvent, OnTabMoved, RoutingStrategies.Tunnel);
            strip.AddHandler(PointerReleasedEvent, OnTabReleased, RoutingStrategies.Tunnel);
            strip.DoubleTapped += OnTabStripDoubleTapped;
        }
    }

    /// <summary>A click on a tab shows it and makes its side the active one (docs/adr/0041).</summary>
    private async void OnTabClick(object? sender, RoutedEventArgs e)
    {
        if (_viewModel is null || e.Source is not Control { DataContext: PanelViewModel tab } source)
        {
            return;
        }

        e.Handled = true;
        // The tab's own close button; a side's last tab stays (its strip is hidden then anyway).
        if (source.Classes.Contains("tabclose"))
        {
            await _viewModel.CloseTabAsync(tab);
        }
        else
        {
            await _viewModel.SelectTabAsync(tab);
        }

        ActiveView.FocusRows();
    }

    /// <summary>A double click where the strip has no tab opens one there, as in editors; on a tab it is two clicks.</summary>
    private async void OnTabStripDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (_viewModel is null || e.Source is not Control { DataContext: not PanelViewModel })
        {
            return;
        }

        e.Handled = true;
        await _viewModel.NewLastTabAsync(ReferenceEquals(sender, RightTabStrip) ? _viewModel.RightTabs : _viewModel.LeftTabs);
        ActiveView.FocusRows();
    }

    private void OnTabPressed(object? sender, PointerPressedEventArgs e)
    {
        ForgetTabDrag();
        if (sender is not Visual strip || !e.GetCurrentPoint(strip).Properties.IsLeftButtonPressed
            || e.Source is not Control { DataContext: PanelViewModel tab } source
            || source.FindAncestorOfType<Button>(includeSelf: true) is not { } button || button.Classes.Contains("tabclose"))
        {
            return;
        }

        _pressedTab = tab;
        _tabPressedAt = e.GetPosition(strip);
    }

    private void OnTabMoved(object? sender, PointerEventArgs e)
    {
        if (_pressedTab is not { } tab || sender is not ItemsControl strip)
        {
            return;
        }

        if (_draggedTab is null)
        {
            Point at = e.GetPosition(strip);
            if ((Math.Abs(at.X - _tabPressedAt.X) < DragThreshold && Math.Abs(at.Y - _tabPressedAt.Y) < DragThreshold)
                || (e.Source as Control)?.FindAncestorOfType<Button>(includeSelf: true) is not { } button)
            {
                return;
            }

            _draggedTab = button;
            button.Classes.Add("dragging");
            button.PointerCaptureLost += OnTabCaptureLost;
        }

        MarkTabDrop(strip, tab, TabDropIndex(strip, e));
    }

    /// <summary>A middle click on a tab closes it, as in browsers; a drag's release puts the tab where it was dropped.</summary>
    private async void OnTabReleased(object? sender, PointerReleasedEventArgs e)
    {
        PanelViewModel? pressed = _pressedTab;
        bool dragged = _draggedTab is not null;
        ForgetTabDrag();
        if (_viewModel is null || sender is not ItemsControl strip)
        {
            return;
        }

        if (dragged && pressed is not null)
        {
            e.Handled = true;   // a drop is not a click: the button never sees this release
            if (TabDropIndex(strip, e) is { } before)
            {
                _viewModel.MoveTab(pressed, before);
            }

            return;
        }

        if (e.InitialPressMouseButton == MouseButton.Middle && e.Source is Control { DataContext: PanelViewModel tab })
        {
            e.Handled = true;
            await _viewModel.CloseTabAsync(tab);
            ActiveView.FocusRows();
        }
    }

    /// <summary>The drag ended without a release here: the window lost the pointer, or the tab closed under it.</summary>
    private void OnTabCaptureLost(object? sender, PointerCaptureLostEventArgs e) => ForgetTabDrag();

    private void ForgetTabDrag()
    {
        _pressedTab = null;
        ClearTabDropMark();
        if (_draggedTab is { } button)
        {
            _draggedTab = null;
            button.Classes.Remove("dragging");
            button.PointerCaptureLost -= OnTabCaptureLost;
        }
    }

    /// <summary>
    /// The index of the tab the dropped one goes before, in reading order over the strip's rows; the count, after the
    /// last; none outside the strip. The panel's coordinates are logical, so right to left needs nothing more.
    /// </summary>
    private static int? TabDropIndex(ItemsControl strip, PointerEventArgs e)
    {
        if (strip.ItemsPanelRoot is not { } panel || !new Rect(strip.Bounds.Size).Contains(e.GetPosition(strip)))
        {
            return null;
        }

        Point at = e.GetPosition(panel);
        for (int i = 0; i < panel.Children.Count; i++)
        {
            Rect tab = panel.Children[i].Bounds;
            if (at.Y < tab.Top || (at.Y < tab.Bottom && at.X < tab.Center.X))
            {
                return i;
            }
        }

        return panel.Children.Count;
    }

    /// <summary>A line on the edge where <paramref name="tab"/> would go; none where it would stay.</summary>
    private void MarkTabDrop(ItemsControl strip, PanelViewModel tab, int? before)
    {
        ClearTabDropMark();
        int from = strip.Items.IndexOf(tab);
        if (before is not { } index || from < 0 || index == from || index == from + 1 || strip.ItemsPanelRoot is not { } panel)
        {
            return;
        }

        (int at, string edge) = index < panel.Children.Count ? (index, "dropbefore") : (index - 1, "dropafter");
        Control marked = panel.Children[at];
        marked.Classes.Add(edge);
        _tabDropMark = (marked, edge);
    }

    private void ClearTabDropMark()
    {
        if (_tabDropMark is var (marked, edge))
        {
            marked.Classes.Remove(edge);
            _tabDropMark = null;
        }
    }
}

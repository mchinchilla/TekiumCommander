using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Tekium.Commander.App.ViewModels;
using Tekium.Commander.Core.Listing;

namespace Tekium.Commander.App.Views;

/// <summary>
/// One panel. Keeps keyboard focus on the cursor row after every items-source swap: without it the list loses focus
/// when its rows are replaced and the arrow keys stop working.
/// </summary>
internal sealed partial class FilePanel : UserControl
{
    private readonly DispatcherTimer _typingPause = new() { Interval = TypeAhead.DefaultPause };
    private PanelViewModel? _panel;

    public FilePanel()
    {
        InitializeComponent();
        _typingPause.Tick += OnTypingPause;
        LocationBox.KeyDown += OnLocationKeyDown;
        RowsList.DoubleTapped += OnRowDoubleTapped;
        AddHandler(GotFocusEvent, OnAnyGotFocus, RoutingStrategies.Bubble);
    }

    /// <summary>
    /// Raised on a double click on a row: the window opens it as Enter would. Without a handler the panel opens folders
    /// and archives itself.
    /// </summary>
    public event EventHandler? OpenRequested;

    /// <summary>Raised when any control inside the panel takes focus: the window makes this panel the active one.</summary>
    public event EventHandler? Activated;

    /// <summary>Moves keyboard focus to the cursor row.</summary>
    public void FocusRows()
    {
        int index = RowsList.SelectedIndex;
        if (index < 0)
        {
            RowsList.Focus(NavigationMethod.Tab);
            return;
        }

        RowsList.ScrollIntoView(index);
        if (RowsList.ContainerFromIndex(index) is Control row)
        {
            row.Focus(NavigationMethod.Directional);
        }
        else
        {
            RowsList.Focus(NavigationMethod.Tab);
        }
    }

    /// <summary>
    /// PageUp/PageDown, Home/End: the cursor moves, not only the view. Left to the list, its scroll viewer scrolled and
    /// the cursor stayed behind, so the next arrow jumped back to it. A page is the rows that fit now, less one kept
    /// in sight: density changes the row height.
    /// </summary>
    /// <param name="step">-1 or 1 for a page up or down; <see cref="int.MinValue"/> or <see cref="int.MaxValue"/> for the first or last row.</param>
    public void MoveCursor(int step)
    {
        int count = RowsList.ItemCount;
        if (_panel is null || count == 0)
        {
            return;
        }

        int current = Math.Max(_panel.SelectedIndex, 0);
        int target = step switch
        {
            int.MinValue => 0,
            int.MaxValue => count - 1,
            _ => current + (step * PageRows()),
        };
        _panel.SelectedIndex = Math.Clamp(target, 0, count - 1);
        FocusRows();
    }

    private int PageRows()
    {
        double viewport = RowsList.Scroll?.Viewport.Height ?? 0;
        // Any row on screen will do: the cursor's may be scrolled away, and rows are all one height.
        double row = 0;
        foreach (Control container in RowsList.GetRealizedContainers())
        {
            row = container.Bounds.Height;
            break;
        }

        return row > 0 && viewport > row ? Math.Max((int)(viewport / row) - 1, 1) : 1;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        if (_panel is not null)
        {
            _panel.RowsShown -= OnRowsShown;
            _panel.PropertyChanged -= OnPanelPropertyChanged;
            _panel.TypeAheadKey -= OnTypeAheadKey;
        }

        _typingPause.Stop();
        _panel = DataContext as PanelViewModel;
        if (_panel is not null)
        {
            _panel.RowsShown += OnRowsShown;
            _panel.PropertyChanged += OnPanelPropertyChanged;
            _panel.TypeAheadKey += OnTypeAheadKey;
        }

        base.OnDataContextChanged(e);
    }

    private void OnRowsShown(object? sender, EventArgs e)
    {
        // Typing in the path or filter box re-sorts on every key: the caret must stay where the user is typing.
        // A listing that completes behind Settings or a question leaves the keyboard there.
        bool focus = _panel?.IsActive == true && !HasOpenWindowOver() && TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is not TextBox;

        // A change made outside (docs/adr/0054): the user may be reading rows far from the cursor, and nothing they did
        // asked to see it. The view stays where it was scrolled.
        if (_panel?.RowsShownForChange == true && RowsList.Scroll is { } scroll)
        {
            Vector offset = scroll.Offset;
            Dispatcher.UIThread.Post(() => KeepView(offset, focus), DispatcherPriority.Loaded);
            return;
        }

        if (focus)
        {
            // After layout, so the container for the cursor row exists.
            Dispatcher.UIThread.Post(FocusRows, DispatcherPriority.Loaded);
        }
    }

    /// <summary>
    /// Puts the view back where it was scrolled. The cursor row still takes the keyboard: it is brought into sight to
    /// exist and be focused, then the view goes back, in the same job, before anything is drawn. The list keeps a focused
    /// row alive out of sight, so the next arrow moves on from it.
    /// </summary>
    private void KeepView(Vector offset, bool focus)
    {
        if (focus)
        {
            FocusRows();
        }

        if (RowsList.Scroll is { } scroll)
        {
            scroll.Offset = offset;
        }
    }

    private bool HasOpenWindowOver()
    {
        if (TopLevel.GetTopLevel(this) is not Window window)
        {
            return false;
        }

        foreach (Window owned in window.OwnedWindows)
        {
            if (owned.IsVisible)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Every keystroke of a search restarts the wait; once it runs out the indicator goes (docs/adr/0026).</summary>
    private void OnTypeAheadKey(object? sender, EventArgs e)
    {
        _typingPause.Stop();
        if (_panel?.TypedText.Length > 0)
        {
            _typingPause.Start();
        }
    }

    /// <summary>The search ended another way (Esc, a move): no wait left to run.</summary>
    private void OnPanelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PanelViewModel.TypedText) && _panel?.TypedText.Length == 0)
        {
            _typingPause.Stop();
        }
    }

    private void OnTypingPause(object? sender, EventArgs e)
    {
        _typingPause.Stop();
        _panel?.ExpireTypeAhead();
        if (_panel?.TypedText.Length > 0)
        {
            _typingPause.Start();   // a key came in just as it ran out: wait again from it
        }
    }

    private void OnAnyGotFocus(object? sender, FocusChangedEventArgs e) => Activated?.Invoke(this, EventArgs.Empty);

    private async void OnLocationKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || _panel is null)
        {
            return;
        }

        e.Handled = true;
        await _panel.GoToLocationAsync();
        FocusRows();
    }

    private async void OnRowDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (OpenRequested is { } open)
        {
            open(this, EventArgs.Empty);
        }
        else if (_panel is not null)
        {
            await _panel.OpenSelectedAsync();
        }
    }
}

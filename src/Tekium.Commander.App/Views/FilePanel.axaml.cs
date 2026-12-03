using System.ComponentModel;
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
        if (_panel?.IsActive == true && !HasOpenWindowOver() && TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is not TextBox)
        {
            // After layout, so the container for the cursor row exists.
            Dispatcher.UIThread.Post(FocusRows, DispatcherPriority.Loaded);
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
        if (_panel is not null)
        {
            await _panel.OpenSelectedAsync();
        }
    }
}

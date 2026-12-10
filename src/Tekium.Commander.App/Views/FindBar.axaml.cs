using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Tekium.Commander.App.Viewing;

namespace Tekium.Commander.App.Views;

/// <summary>
/// The bar a viewer finds text with (docs/adr/0061). Each viewer's window puts one above what it shows and hands it
/// every key first: the bar knows which ones are its own, and which ones were typed in its box and so are nobody else's.
/// </summary>
internal sealed partial class FindBar : UserControl
{
    public FindBar()
    {
        InitializeComponent();
        PreviousButton.Click += (_, _) => Model?.Request(forward: false);
        NextButton.Click += (_, _) => Model?.Request(forward: true);
        CloseButton.Click += (_, _) => Dismiss();
    }

    /// <summary>The bar closed: the window gives the keyboard back to what it shows.</summary>
    public event EventHandler? Dismissed;

    private FindBarViewModel? Model => DataContext as FindBarViewModel;

    /// <summary>Opens the bar with the keyboard in its box, the text there selected so typing replaces it.</summary>
    public void Show()
    {
        if (Model is not { } model)
        {
            return;
        }

        model.Open();
        UpdateLayout();   // hidden until now, the bar was never laid out: its box is in no window yet and cannot take the keyboard
        Box.Focus();
        Box.SelectAll();
    }

    /// <summary>
    /// Takes a key the window received, if it is one of the bar's or was typed in the bar. True: the window does nothing
    /// else with it. A key typed in the box is left unhandled on purpose, so the box still gets its text: a window that
    /// scrolled a page on Space would swallow the space.
    /// </summary>
    public bool TakeKey(KeyEventArgs e)
    {
        if (Model is not { } model)
        {
            return false;
        }

        bool plain = e.KeyModifiers == KeyModifiers.None;
        bool shifted = e.KeyModifiers == KeyModifiers.Shift;
        bool inside = model.IsOpen && e.Source is Visual source && (source == this || this.IsVisualAncestorOf(source));
        switch (e.Key)
        {
            case Key.F7 when plain:
            case Key.F when e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta:
                Show();
                break;
            case Key.F3 when model.IsOpen && (plain || shifted):
            case Key.Enter when inside && (plain || shifted):
                model.Request(forward: plain);
                break;
            case Key.Escape when plain && model.IsSearching:
                model.Stop();
                break;
            case Key.Escape when plain && model.IsOpen:
                Dismiss();
                break;
            default:
                return inside;
        }

        e.Handled = true;
        return true;
    }

    private void Dismiss()
    {
        Model?.Close();
        Dismissed?.Invoke(this, EventArgs.Empty);
    }
}

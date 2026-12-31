using Avalonia.Controls;
using Avalonia.Input;
using Tekium.Commander.App.Localization;

namespace Tekium.Commander.App.Views;

/// <summary>
/// The menu a right click opens on what a viewer shows (docs/adr/0068): the same in every viewer that copies. The keys
/// it names belong to the window.
/// </summary>
internal sealed class ViewerMenu : ContextMenu
{
    private readonly Strings _strings;
    private readonly Func<bool> _canCopy;
    private readonly MenuItem _selectAll;

    /// <param name="strings">The catalog, read each time it opens.</param>
    /// <param name="copy">Copies what is selected.</param>
    /// <param name="canCopy">Whether there is something to copy now.</param>
    /// <param name="selectAll">Selects everything; null where there is nothing to select, as in an image.</param>
    public ViewerMenu(Strings strings, Action copy, Func<bool> canCopy, Action? selectAll)
    {
        _strings = strings;
        _canCopy = canCopy;
        KeyModifiers command = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        Copy = new MenuItem { InputGesture = new KeyGesture(Key.C, command) };
        Copy.Click += (_, _) => copy();
        _selectAll = new MenuItem { InputGesture = new KeyGesture(Key.A, command), IsVisible = selectAll is not null };
        _selectAll.Click += (_, _) => selectAll?.Invoke();
        Items.Add(Copy);
        Items.Add(_selectAll);
        Opening += (_, _) => Refresh();
    }

    internal MenuItem Copy { get; }

    protected override Type StyleKeyOverride => typeof(ContextMenu);

    private void Refresh()
    {
        Copy.Header = _strings.ViewerCopy;
        Copy.IsEnabled = _canCopy();
        _selectAll.Header = _strings.ViewerSelectAll;
    }
}

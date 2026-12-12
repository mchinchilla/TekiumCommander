using CommunityToolkit.Mvvm.ComponentModel;
using Tekium.Commander.App.Localization;
using Tekium.Commander.Core.Settings;

namespace Tekium.Commander.App.ViewModels;

/// <summary>One button in Settings' toolbar list (docs/adr/0033): its name, and whether the toolbar shows it.</summary>
internal sealed partial class ToolbarButtonOption : ObservableObject
{
    private readonly Action<ToolbarButtons, bool> _choose;
    private bool _isOn;

    public ToolbarButtonOption(ToolbarButtons button, bool isOn, Strings strings, Action<ToolbarButtons, bool> choose)
    {
        Button = button;
        _isOn = isOn;
        Strings = strings;
        _choose = choose;
    }

    public ToolbarButtons Button { get; }

    public Strings Strings { get; }

    public string Label => LabelOf(Button, Strings);

    public bool IsOn
    {
        get => _isOn;
        set
        {
            if (SetProperty(ref _isOn, value))
            {
                _choose(Button, value);
            }
        }
    }

    /// <summary>The button's name, as the toolbar and Settings show it. Operations reuse the function keys' words,
    /// packing and unpacking their dialogs' titles.</summary>
    public static string LabelOf(ToolbarButtons button, Strings strings) => button switch
    {
        ToolbarButtons.Back => strings.ToolbarButtonBack,
        ToolbarButtons.Forward => strings.ToolbarButtonForward,
        ToolbarButtons.Up => strings.ToolbarButtonUp,
        ToolbarButtons.Refresh => strings.ToolbarButtonRefresh,
        ToolbarButtons.Copy => strings.FkeysCopy,
        ToolbarButtons.Move => strings.FkeysMove,
        ToolbarButtons.NewFolder => strings.FkeysNewFolder,
        ToolbarButtons.Delete => strings.FkeysDelete,
        ToolbarButtons.Pack => strings.DialogPackTitle,
        ToolbarButtons.Unpack => strings.DialogUnpackTitle,
        ToolbarButtons.TestArchives => strings.ToolbarButtonTestArchives,
        ToolbarButtons.Undo => strings.ToolbarButtonUndo,
        ToolbarButtons.Connections => strings.ToolbarButtonConnections,
        ToolbarButtons.Rename => strings.DialogRenameTitle,
        ToolbarButtons.Search => strings.FkeysFind,
        ToolbarButtons.CompareContent => strings.ToolbarButtonCompareContent,
        _ => throw new ArgumentOutOfRangeException(nameof(button), button, "Not a single toolbar button."),
    };

    /// <summary>The language changed: the label follows.</summary>
    public void Relabel() => OnPropertyChanged(nameof(Label));
}

using Avalonia.Input;

namespace Tekium.Commander.App.Operations;

/// <summary>
/// The keys that delete the marked entries, or the one under the cursor (docs/adr/0013, 0055). F8 and Shift+F8 on every
/// system, as in Total Commander; besides, each system's own: Delete and Shift+Delete on Windows and Linux, as in
/// Explorer and the Linux file managers; ⌘⌫ and ⌘⌥⌫ on macOS, as in Finder. Never in a text box: there they edit text.
/// </summary>
internal static class DeleteKeys
{
    /// <summary>What <paramref name="key"/> with <paramref name="modifiers"/> deletes, on macOS or elsewhere.</summary>
    /// <returns><see cref="DeleteKind.Trash"/> or <see cref="DeleteKind.Permanent"/>; null when it is no delete key there.</returns>
    public static DeleteKind? Of(Key key, KeyModifiers modifiers, bool mac) => (key, modifiers) switch
    {
        (Key.F8, KeyModifiers.None) => DeleteKind.Trash,
        (Key.F8, KeyModifiers.Shift) => DeleteKind.Permanent,
        (Key.Delete, KeyModifiers.None) when !mac => DeleteKind.Trash,
        (Key.Delete, KeyModifiers.Shift) when !mac => DeleteKind.Permanent,
        (Key.Back, KeyModifiers.Meta) when mac => DeleteKind.Trash,
        (Key.Back, KeyModifiers.Meta | KeyModifiers.Alt) when mac => DeleteKind.Permanent,
        _ => null,
    };

    /// <summary>The trash key shown in the toolbar's tooltip, beside F8. Never translated (invariant 11).</summary>
    public static string TrashShortcut(bool mac) => mac ? "F8, ⌘⌫" : "F8, Delete";
}

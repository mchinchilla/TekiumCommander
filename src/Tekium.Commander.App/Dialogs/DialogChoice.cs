using System.Windows.Input;

namespace Tekium.Commander.App.Dialogs;

/// <summary>One button of a dialog. Id 0 is the cancel choice (see <see cref="DialogAnswer"/>).</summary>
internal sealed class DialogChoice(int id, string label)
{
    public int Id => id;

    public string Label => label;

    /// <summary>Enter presses it. Destructive confirmations never are: Enter must not delete for good.</summary>
    public bool IsDefault { get; init; }

    /// <summary>Esc presses it.</summary>
    public bool IsCancel { get; init; }

    /// <summary>Only with something typed: an SSH password or passphrase is never empty.</summary>
    public bool NeedsInput { get; init; }

    /// <summary>Shown as dangerous.</summary>
    public bool IsDanger { get; init; }

    /// <summary>Set by the dialog that owns it.</summary>
    public ICommand? Command { get; internal set; }
}

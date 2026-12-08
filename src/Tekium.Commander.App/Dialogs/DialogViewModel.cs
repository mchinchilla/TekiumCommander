using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Tekium.Commander.App.Dialogs;

/// <summary>
/// Every question the app asks has this shape: a message, some lines, maybe a text to type and a check box, and a row
/// of choices; perhaps a list to pick from. One window shows them all, so they behave alike (Enter, Esc, direction, focus).
/// </summary>
internal sealed partial class DialogViewModel : ObservableObject
{
    public DialogViewModel(string title, string? message, IReadOnlyList<DialogChoice> choices)
    {
        Title = title;
        Message = message;
        Choices = choices;
        var commands = new List<RelayCommand>();
        foreach (DialogChoice choice in choices)
        {
            var command = new RelayCommand(
                () => Answered?.Invoke(this, new DialogAnswer(choice.Id, Input, ForAll, SelectedOption)),
                () => !choice.NeedsInput || Input.Length > 0);
            choice.Command = command;
            if (choice.NeedsInput)
            {
                commands.Add(command);
            }
        }

        _needInput = [.. commands];
    }

    /// <summary>The choices that wait for something typed: told again as the text changes.</summary>
    private readonly RelayCommand[] _needInput;

    partial void OnInputChanged(string value)
    {
        foreach (RelayCommand command in _needInput)
        {
            command.NotifyCanExecuteChanged();
        }
    }

    /// <summary>A choice was made; the window closes with it.</summary>
    public event EventHandler<DialogAnswer>? Answered;

    public string Title { get; }

    public string? Message { get; }

    public bool HasMessage => Message is not null;

    public IReadOnlyList<DialogChoice> Choices { get; }

    public IReadOnlyList<string> Lines { get; init; } = [];

    public bool HasLines => Lines.Count > 0;

    /// <summary>Why the last answer was refused, already translated.</summary>
    public string? Problem { get; init; }

    public bool HasProblem => Problem is not null;

    public bool HasInput { get; init; }

    /// <summary>How much of the input starts selected, from its start; null selects it all.</summary>
    public int? InputSelected { get; init; }

    /// <summary>The input is a secret: masked as typed, never pre-filled, and not copyable.</summary>
    public bool IsSecret { get; init; }

    /// <summary>The mask glyph for a secret; none otherwise.</summary>
    public char Mask => IsSecret ? '\u2022' : '\0';

    [ObservableProperty]
    public partial string Input { get; set; } = string.Empty;

    public string? ForAllLabel { get; init; }

    public bool HasForAll => ForAllLabel is not null;

    [ObservableProperty]
    public partial bool ForAll { get; set; }

    /// <summary>A list to pick one from (the pack dialog's formats), with its label.</summary>
    public IReadOnlyList<string> Options { get; init; } = [];

    public string? OptionsLabel { get; init; }

    public bool HasOptions => Options.Count > 0;

    [ObservableProperty]
    public partial int SelectedOption { get; set; }
}

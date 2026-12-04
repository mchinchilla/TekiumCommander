namespace Tekium.Commander.App.Dialogs;

/// <summary>
/// How a dialog was closed. <c>default</c> is the cancel answer: choice 0 is always the cancel choice, so closing the
/// window any other way (the title bar, Esc, the operation ending) reads as cancel.
/// </summary>
/// <param name="Choice">Id of the button chosen; 0 is cancel.</param>
/// <param name="Input">The text typed, when the dialog asks for one.</param>
/// <param name="ForAll">The check box, when the dialog has one.</param>
/// <param name="Option">The option picked in the list, when the dialog has one.</param>
internal readonly record struct DialogAnswer(int Choice, string? Input, bool ForAll, int Option = 0);

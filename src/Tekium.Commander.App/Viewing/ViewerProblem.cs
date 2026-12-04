namespace Tekium.Commander.App.Viewing;

/// <summary>The file cannot be viewed; why, in the user's language.</summary>
/// <param name="Message">The reason, to show in a dialog.</param>
internal readonly record struct ViewerProblem(string Message);

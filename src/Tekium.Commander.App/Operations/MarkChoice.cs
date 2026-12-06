namespace Tekium.Commander.App.Operations;

/// <summary>What the + or − dialog was told to mark or unmark (docs/adr/0050).</summary>
/// <param name="Pattern">The pattern, as typed.</param>
/// <param name="Folders">Whether folders count too, not only files.</param>
internal readonly record struct MarkChoice(string Pattern, bool Folders);

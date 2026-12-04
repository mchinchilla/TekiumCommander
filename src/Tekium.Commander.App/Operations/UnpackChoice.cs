namespace Tekium.Commander.App.Operations;

/// <summary>Where the unpack dialog was told to put what archives hold (docs/adr/0042 §2).</summary>
/// <param name="Target">The folder, as typed.</param>
/// <param name="FolderPerArchive">Whether each archive gets a folder of its own there.</param>
internal readonly record struct UnpackChoice(string Target, bool FolderPerArchive);

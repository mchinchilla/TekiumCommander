namespace Tekium.Commander.App.Updates;

/// <summary>The feed has nothing newer than what runs.</summary>
/// <param name="CurrentVersion">The version running.</param>
internal readonly record struct UpToDate(string CurrentVersion);

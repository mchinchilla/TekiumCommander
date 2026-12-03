namespace Tekium.Commander.App.Updates;

/// <summary>The last update check that got an answer.</summary>
/// <param name="Time">When it was.</param>
internal readonly record struct LastChecked(DateTimeOffset Time);

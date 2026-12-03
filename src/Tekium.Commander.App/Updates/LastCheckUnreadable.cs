namespace Tekium.Commander.App.Updates;

/// <summary>The record is there but could not be read.</summary>
/// <param name="Reason">For the log; never shown.</param>
internal readonly record struct LastCheckUnreadable(string Reason);

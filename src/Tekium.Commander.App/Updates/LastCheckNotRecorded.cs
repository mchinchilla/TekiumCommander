namespace Tekium.Commander.App.Updates;

/// <summary>The record could not be written: tomorrow's check may come a day early.</summary>
/// <param name="Reason">For the log; never shown.</param>
internal readonly record struct LastCheckNotRecorded(string Reason);

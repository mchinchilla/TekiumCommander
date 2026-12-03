namespace Tekium.Commander.App.Updates;

/// <summary>Looking, downloading or installing did not work: the network, the feed, a package that did not check out.</summary>
/// <param name="Reason">The system's own words: shown after a translated lead, never translated itself.</param>
internal readonly record struct UpdateFailed(string Reason);

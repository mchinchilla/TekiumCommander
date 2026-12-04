namespace Tekium.Commander.App.Viewing;

/// <summary>The decoder could not make an image of the content: damaged past its headers.</summary>
/// <param name="Why">What the codec said; for diagnostics, never shown.</param>
internal readonly record struct ImageUndecodable(string Why);

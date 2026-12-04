namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>The viewer shows this file. The most confident viewer opens it; on a tie, the first registered.</summary>
/// <param name="Confidence">
/// From 1 to 100 (docs/adr/0035 §3): 90 for a format signature, 60 when the content confirms what the name says, 20 when
/// only the content does.
/// </param>
public readonly record struct Matched(int Confidence);

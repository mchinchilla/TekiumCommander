namespace Tekium.Commander.Core.Listing;

/// <summary>What to look for after a keystroke (docs/adr/0026).</summary>
/// <param name="Prefix">The start of the name; empty when nothing is being typed.</param>
/// <param name="Cycle">
/// The same character typed again: look for the next name starting with it after the cursor, instead of the first
/// one from the top.
/// </param>
internal readonly record struct TypeAheadQuery(string Prefix, bool Cycle);

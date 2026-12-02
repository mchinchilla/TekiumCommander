namespace Tekium.Commander.Core.Localization;

/// <summary>The catalog cannot be read. Expected (a hand-edited file); the language falls back to English.</summary>
/// <param name="Line">1-based line of the first problem.</param>
/// <param name="Reason">For the log; never shown.</param>
internal readonly record struct PoMalformed(int Line, string Reason);

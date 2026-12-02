namespace Tekium.Commander.Abstractions.Modules;

/// <summary>Another module already opens files with that suffix; the first registration wins.</summary>
/// <param name="Suffix">The suffix asked for.</param>
/// <param name="OwnerModuleId">The module that has it.</param>
public readonly record struct SuffixTaken(string Suffix, string OwnerModuleId);

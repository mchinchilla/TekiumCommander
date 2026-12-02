namespace Tekium.Commander.Abstractions.Modules;

/// <summary>Another module already serves this scheme; the first registration wins.</summary>
/// <param name="Scheme">The contested scheme.</param>
/// <param name="OwnerModuleId">Module that registered it first.</param>
public readonly record struct SchemeTaken(string Scheme, string OwnerModuleId);

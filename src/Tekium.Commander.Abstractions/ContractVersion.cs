namespace Tekium.Commander.Abstractions;

/// <summary>
/// Version of the host↔plugin contract, also this assembly's version: a plugin's reference to it records the version it
/// was built against. Which versions load: docs/adr/0007 and 0015.
/// </summary>
public static class ContractVersion
{
    /// <summary>Incremented on any breaking change, including a new case in a public union.</summary>
    public const int Major = 0;

    /// <summary>Incremented on additive, non-breaking changes.</summary>
    public const int Minor = 12;
}

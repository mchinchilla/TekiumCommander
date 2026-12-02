namespace Tekium.Commander.Abstractions;

/// <summary>
/// Version of the host↔plugin contract. A plugin built against a different <see cref="Major"/> is not loaded.
/// See docs/adr/0007.
/// </summary>
public static class ContractVersion
{
    /// <summary>Incremented on any breaking change, including a new case in a public union.</summary>
    public const int Major = 0;

    /// <summary>Incremented on additive, non-breaking changes.</summary>
    public const int Minor = 2;
}

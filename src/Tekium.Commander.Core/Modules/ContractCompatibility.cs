namespace Tekium.Commander.Core.Modules;

/// <summary>Whether a host loads a plugin built against a given contract version (docs/adr/0007).</summary>
internal static class ContractCompatibility
{
    /// <summary>
    /// Same major always. Before 1.0 any minor may break, so the minor must match exactly; from 1.0 a minor only adds,
    /// so a plugin built against an older or equal minor loads.
    /// </summary>
    public static bool Accepts(int hostMajor, int hostMinor, int pluginMajor, int pluginMinor) =>
        pluginMajor == hostMajor && (hostMajor == 0 ? pluginMinor == hostMinor : pluginMinor <= hostMinor);
}

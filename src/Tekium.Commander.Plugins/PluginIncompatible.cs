namespace Tekium.Commander.Plugins;

/// <summary>Built against a contract this host does not load (docs/adr/0007).</summary>
internal readonly record struct PluginIncompatible(string Id, int ContractMajor, int ContractMinor);

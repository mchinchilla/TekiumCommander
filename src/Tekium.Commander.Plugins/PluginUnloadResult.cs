using System.Diagnostics.CodeAnalysis;

namespace Tekium.Commander.Plugins;

/// <summary>What unloading a plugin did. Switch on it exhaustively, never with <c>_</c>.</summary>
[SuppressMessage(
    "Performance",
    "CA1815:Override equals and operator equals on value types",
    Justification = "C# 15 union: consumed by exhaustive pattern matching, never compared. The analyzer predates unions.")]
internal union PluginUnloadResult(PluginUnloading, PluginNotLoaded);

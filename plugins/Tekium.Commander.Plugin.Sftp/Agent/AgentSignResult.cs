using System.Diagnostics.CodeAnalysis;

namespace Tekium.Commander.Plugin.Sftp.Agent;

/// <summary>What asking the agent to sign gave. Switch on it exhaustively, never with <c>_</c>.</summary>
[SuppressMessage(
    "Performance",
    "CA1815:Override equals and operator equals on value types",
    Justification = "C# 15 union: consumed by exhaustive pattern matching, never compared. The analyzer predates unions.")]
internal union AgentSignResult(AgentSigned, AgentUnavailable);

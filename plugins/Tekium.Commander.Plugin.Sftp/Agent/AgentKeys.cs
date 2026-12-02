namespace Tekium.Commander.Plugin.Sftp.Agent;

/// <summary>The keys the agent holds, of the types this plugin signs in with, in the agent's order.</summary>
internal readonly record struct AgentKeys(IReadOnlyList<AgentIdentity> Keys);

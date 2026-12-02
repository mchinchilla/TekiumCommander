namespace Tekium.Commander.Plugin.Sftp.Agent;

/// <summary>The agent could not help this time.</summary>
internal readonly record struct AgentUnavailable(AgentProblem Problem);

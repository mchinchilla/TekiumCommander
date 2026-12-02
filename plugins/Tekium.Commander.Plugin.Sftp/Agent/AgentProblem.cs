namespace Tekium.Commander.Plugin.Sftp.Agent;

/// <summary>Why the agent gave nothing usable. None of these stops a connection: the other credentials are tried.</summary>
internal enum AgentProblem
{
    /// <summary>No agent: no socket configured, nothing listening there, or a path no socket can have.</summary>
    NotRunning,

    /// <summary>Connected, and no answer within the bound: a stalled agent, or one waiting on a confirmation.</summary>
    NoAnswer,

    /// <summary>An answer that is not the agent protocol, or larger than any real answer.</summary>
    Malformed,

    /// <summary>The agent said no (SSH_AGENT_FAILURE): locked, the key removed, or the user declined to confirm.</summary>
    Refused,
}

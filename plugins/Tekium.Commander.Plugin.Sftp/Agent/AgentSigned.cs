namespace Tekium.Commander.Plugin.Sftp.Agent;

/// <summary>The agent's signature, encoded as SSH sends it: the algorithm's name, then the signature.</summary>
internal readonly record struct AgentSigned(byte[] Signature);

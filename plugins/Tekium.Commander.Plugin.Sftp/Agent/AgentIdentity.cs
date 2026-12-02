namespace Tekium.Commander.Plugin.Sftp.Agent;

/// <summary>A key the agent holds: its public blob and the type the blob names. The comment is never read.</summary>
internal sealed record AgentIdentity(byte[] Blob, string Type);

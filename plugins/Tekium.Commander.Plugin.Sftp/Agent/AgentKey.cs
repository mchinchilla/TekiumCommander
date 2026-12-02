using Renci.SshNet;
using Renci.SshNet.Security;

namespace Tekium.Commander.Plugin.Sftp.Agent;

/// <summary>
/// One agent key as SSH.NET's key source. An RSA key signs with rsa-sha2-512 only: one algorithm per key, as OpenSSH
/// offers, so a key the server does not accept costs one failure, not three (servers cut the connection after a few).
/// </summary>
internal sealed class AgentKey : IPrivateKeySource
{
    public AgentKey(SshAgent agent, AgentIdentity identity)
    {
        Agent = agent;
        Identity = identity;
        HostKeyAlgorithms = identity.Type == "ssh-rsa"
            ? [new AgentHostAlgorithm("rsa-sha2-512", this, SshAgent.RsaSha512)]
            : [new AgentHostAlgorithm(identity.Type, this, 0)];
    }

    public SshAgent Agent { get; }

    public AgentIdentity Identity { get; }

    /// <summary>Set once the agent refused to sign with this key: not asked again during this connection.</summary>
    public bool Refused { get; set; }

    public IReadOnlyCollection<HostAlgorithm> HostKeyAlgorithms { get; }
}

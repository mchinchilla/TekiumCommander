using System.Buffers.Binary;
using System.Text;
using Renci.SshNet.Security;
using Tekium.Commander.Plugin.Sftp.Trust;

namespace Tekium.Commander.Plugin.Sftp.Agent;

/// <summary>
/// Signs the sign-in request through the agent. When the agent cannot sign, the signature sent is a well-formed empty
/// one: the server refuses that key and SSH.NET goes on with the next credential. Throwing instead would end the whole
/// connection, since nothing in SSH.NET catches it (docs/adr/0023 §3b).
/// </summary>
internal sealed class AgentHostAlgorithm(string name, AgentKey key, uint flags) : HostAlgorithm(name)
{
    public override byte[] Data => key.Identity.Blob;

    public override byte[] Sign(byte[] data)
    {
        if (!key.Refused)
        {
            AgentSignResult result = key.Agent.Sign(key.Identity.Blob, data, flags);
            // An agent that ignores the flags signs RSA with SHA-1 under another name: the server would refuse it.
            if (result.Value is AgentSigned signed && KnownHosts.TypeOf(signed.Signature) == Name)
            {
                return signed.Signature;
            }

            key.Refused = true;
        }

        return Unsigned(Name);
    }

    /// <summary>Agent keys only sign the user in; they never verify a server.</summary>
    public override bool VerifySignature(byte[] data, byte[] signature) =>
        throw new NotSupportedException("An agent key never verifies a server's signature.");

    /// <summary>string algorithm, string empty-signature: parses, and never verifies.</summary>
    private static byte[] Unsigned(string algorithm)
    {
        byte[] name = Encoding.ASCII.GetBytes(algorithm);
        byte[] blob = new byte[4 + name.Length + 4];
        BinaryPrimitives.WriteUInt32BigEndian(blob, (uint)name.Length);
        name.CopyTo(blob, 4);
        return blob;
    }
}

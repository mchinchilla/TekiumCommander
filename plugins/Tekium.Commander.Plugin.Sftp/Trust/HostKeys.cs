namespace Tekium.Commander.Plugin.Sftp.Trust;

/// <summary>The keys known files hold for one server.</summary>
/// <param name="Known">Public key blobs, as the SSH wire format writes them.</param>
/// <param name="Revoked">Blobs marked <c>@revoked</c> for this server.</param>
internal sealed record HostKeys(IReadOnlyList<byte[]> Known, IReadOnlyList<byte[]> Revoked)
{
    /// <summary>The key types known, in file order: the server is asked for these only, so it cannot pick another
    /// type it also has and look changed (docs/adr/0023).</summary>
    public IReadOnlyList<string> KnownTypes
    {
        get
        {
            List<string> types = [];
            foreach (byte[] key in Known)
            {
                if (KnownHosts.TypeOf(key) is { } type && !types.Contains(type))
                {
                    types.Add(type);
                }
            }

            return types;
        }
    }

    public HostKeyVerdict Judge(ReadOnlySpan<byte> offered)
    {
        foreach (byte[] key in Revoked)
        {
            if (offered.SequenceEqual(key))
            {
                return HostKeyVerdict.Revoked;
            }
        }

        foreach (byte[] key in Known)
        {
            if (offered.SequenceEqual(key))
            {
                return HostKeyVerdict.Trusted;
            }
        }

        return Known.Count > 0 ? HostKeyVerdict.Changed : HostKeyVerdict.Unknown;
    }
}

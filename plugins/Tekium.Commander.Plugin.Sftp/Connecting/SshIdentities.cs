using Renci.SshNet;
using Renci.SshNet.Common;

using Tekium.Commander.Plugin.Sftp.Agent;

namespace Tekium.Commander.Plugin.Sftp.Connecting;

/// <summary>
/// The user's key files (OpenSSH's default names) and the passphrases given for them, in memory only
/// (docs/adr/0021). Keys are loaded for each connection and disposed after it: SSH.NET only needs them to sign in.
/// </summary>
internal sealed class SshIdentities(IReadOnlyList<string> files)
{
    private readonly Lock _lock = new();
    private readonly Dictionary<string, string> _passphrases = [];

    /// <summary>The default files under an OpenSSH folder, in the order OpenSSH tries them.</summary>
    public static IReadOnlyList<string> DefaultFiles(string sshFolder) =>
        [Path.Combine(sshFolder, "id_ed25519"), Path.Combine(sshFolder, "id_ecdsa"), Path.Combine(sshFolder, "id_rsa")];

    /// <param name="configured">The files <c>~/.ssh/config</c> names for this server, used instead of the defaults; null for the defaults.</param>
    /// <param name="held">Keys the agent holds: a file whose public key (its <c>.pub</c>) is one of them is left to
    /// the agent, so its passphrase is never asked.</param>
    /// <param name="locked">Encrypted files with no passphrase yet, or a wrong one.</param>
    /// <returns>The keys that loaded. The caller disposes them.</returns>
    public List<LoadedKey> Load(IReadOnlyList<string>? configured, IReadOnlyList<AgentIdentity> held, out List<string> locked)
    {
        ArgumentNullException.ThrowIfNull(held);
        List<LoadedKey> keys = [];
        locked = [];
        foreach (string file in configured ?? files)
        {
            if (!File.Exists(file) || IsHeld(file, held))
            {
                continue;
            }

            string? passphrase;
            lock (_lock)
            {
                _passphrases.TryGetValue(file, out passphrase);
            }

            try
            {
#pragma warning disable CA2000 // Owned by the returned list: the caller disposes every key in it.
                keys.Add(new LoadedKey(file, passphrase is null ? new PrivateKeyFile(file) : new PrivateKeyFile(file, passphrase)));
#pragma warning restore CA2000
            }
            catch (SshPassPhraseNullOrEmptyException)
            {
                locked.Add(file);
            }
            catch (SshException) when (passphrase is not null)
            {
                Forget(file);   // a wrong passphrase: asked again
                locked.Add(file);
            }
            catch (Exception exception) when (exception is SshException or IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException or ArgumentException)
            {
                // A key this library cannot read, or cannot read now: the others are still tried.
            }
        }

        return keys;
    }

    /// <summary>
    /// The agent's keys that one of <paramref name="configured"/> (or the default files) names: what
    /// <c>IdentitiesOnly</c> leaves the agent to offer (docs/adr/0052). A key held only by the agent, with its
    /// <c>.pub</c> or the public key itself as the <c>IdentityFile</c>, still signs in.
    /// </summary>
    public List<AgentIdentity> Named(IReadOnlyList<AgentIdentity> held, IReadOnlyList<string>? configured)
    {
        ArgumentNullException.ThrowIfNull(held);
        var named = new List<AgentIdentity>();
        foreach (string file in configured ?? files)
        {
            if ((PublicKey(file + ".pub") ?? PublicKey(file)) is { } blob)
            {
                foreach (AgentIdentity identity in held)
                {
                    if (identity.Blob.AsSpan().SequenceEqual(blob) && !named.Contains(identity))
                    {
                        named.Add(identity);
                    }
                }
            }
        }

        return named;
    }

    /// <summary>Whether the file's <c>.pub</c> names a key the agent holds. An unreadable or odd .pub is not.</summary>
    private static bool IsHeld(string file, IReadOnlyList<AgentIdentity> held)
    {
        if (held.Count == 0 || PublicKey(file + ".pub") is not { } blob)
        {
            return false;   // no .pub (or unreadable): the file itself is tried, as OpenSSH does
        }

        foreach (AgentIdentity identity in held)
        {
            if (identity.Blob.AsSpan().SequenceEqual(blob))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The key blob of a public key file (<c>type base64 comment</c>); null when the file is not one or cannot be read.</summary>
    private static byte[]? PublicKey(string file)
    {
        string text;
        try
        {
            var info = new FileInfo(file);
            if (!info.Exists || info.Length > 64 * 1024)
            {
                return null;
            }

            text = File.ReadAllText(file);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;   // the boundary of a file the user owns: not a public key we can read
        }

        string[] fields = text.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        byte[] blob = new byte[fields.Length > 1 ? fields[1].Length : 0];
        // A private key file is not mistaken for one: its "-----BEGIN OPENSSH" is not base64.
        return fields.Length >= 2 && Convert.TryFromBase64String(fields[1], blob, out int length)
            ? blob.AsSpan(0, length).ToArray()
            : null;
    }

    public void Remember(string file, string passphrase)
    {
        lock (_lock)
        {
            _passphrases[file] = passphrase;
        }
    }

    private void Forget(string file)
    {
        lock (_lock)
        {
            _passphrases.Remove(file);
        }
    }
}

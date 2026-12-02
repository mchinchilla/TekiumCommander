using Renci.SshNet;
using Renci.SshNet.Common;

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

    /// <param name="locked">Encrypted files with no passphrase yet, or a wrong one.</param>
    /// <returns>The keys that loaded. The caller disposes them.</returns>
    public List<PrivateKeyFile> Load(out List<string> locked)
    {
        List<PrivateKeyFile> keys = [];
        locked = [];
        foreach (string file in files)
        {
            if (!File.Exists(file))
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
                keys.Add(passphrase is null ? new PrivateKeyFile(file) : new PrivateKeyFile(file, passphrase));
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

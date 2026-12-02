using System.Net.Sockets;
using Renci.SshNet;
using Renci.SshNet.Common;
using Renci.SshNet.Messages.Transport;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Prompts;
using Tekium.Commander.Plugin.Sftp.Sessions;
using Tekium.Commander.Plugin.Sftp.Trust;

namespace Tekium.Commander.Plugin.Sftp.Connecting;

/// <summary>
/// Opens one authenticated connection (docs/adr/0021, 0023). SSH.NET asks about the host key, and wants credentials,
/// synchronously inside the handshake; the user's answer is asynchronous. So a handshake is never held open behind a
/// question: an attempt that needs one ends, the question is asked, and the next attempt carries the answer, accepting
/// exactly the key the user saw. Passwords and passphrases stay in memory for the life of the module, so connecting
/// again after a dropped connection asks nothing.
/// </summary>
internal sealed class SshConnector(HostKeyStore store, IUserPrompts prompts, SshIdentities identities)
{
    /// <summary>How long a server may take to accept the connection and finish the handshake.</summary>
    public static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(15);

    private const int MaxAttempts = 8;
    private const int MaxPasswordTries = 3;

    private readonly Lock _lock = new();
    private readonly Dictionary<VfsAuthority, string> _passwords = [];

    public async Task<ConnectResult> ConnectAsync(VfsAuthority authority, CancellationToken cancellationToken)
    {
        byte[]? accepted = null;
        HashSet<string> askedKeys = [];
        int passwordTries = 0;
        for (int attempt = 0; attempt < MaxAttempts; attempt++)
        {
            // The other case is KnownHostsUnreadable: trust nothing, ask nothing.
            if (store.Lookup(authority).Value is not HostKeys known)
            {
                return new ConnectRefused(UnavailableReason.HostKeyDeclined);
            }

            List<PrivateKeyFile> keys = identities.Load(out List<string> locked);
            try
            {
                Attempt outcome = await AttemptAsync(authority, known, accepted, keys, cancellationToken).ConfigureAwait(false);
                switch (outcome.Kind)
                {
                    case AttemptKind.Connected:
                        return new Connected(outcome.Client!);

                    case AttemptKind.Refused:
                        return new ConnectRefused(outcome.Reason);

                    case AttemptKind.Cancelled:
                        return new Cancelled();

                    case AttemptKind.UnknownHostKey:
                        HostKeyAnswer answer = await prompts.AskHostKeyAsync(
                            new HostKeyQuestion(authority, KnownHosts.TypeOf(outcome.HostKey) ?? "", "SHA256:" + outcome.Fingerprint),
                            cancellationToken).ConfigureAwait(false);
                        switch (answer)
                        {
                            case HostKeyTrusted trusted:
                                accepted = outcome.HostKey;
                                if (trusted.Remember)
                                {
                                    // Not saved is not refused: trusted for this session, and asked again next time.
                                    _ = store.Remember(authority, accepted);
                                }

                                break;
                            case Declined:
                                return new ConnectRefused(UnavailableReason.HostKeyDeclined);
                            case Cancelled:
                                return new Cancelled();
                        }

                        break;

                    case AttemptKind.NeedsCredentials:
                        if (Next(locked, askedKeys) is { } file)
                        {
                            askedKeys.Add(file);
                            SecretAnswer passphrase = await prompts.AskSecretAsync(
                                new SecretQuestion(authority, SecretKind.KeyPassphrase, file), cancellationToken).ConfigureAwait(false);
                            switch (passphrase)
                            {
                                case SecretGiven given:
                                    identities.Remember(file, given.Secret);
                                    break;
                                case Declined:
                                    break;   // try the next key, then a password
                                case Cancelled:
                                    return new Cancelled();
                            }

                            break;
                        }

                        Forget(authority);
                        if (++passwordTries > MaxPasswordTries)
                        {
                            return new ConnectRefused(UnavailableReason.AuthenticationFailed);
                        }

                        SecretAnswer password = await prompts.AskSecretAsync(
                            new SecretQuestion(authority, SecretKind.Password, null), cancellationToken).ConfigureAwait(false);
                        switch (password)
                        {
                            case SecretGiven given:
                                lock (_lock)
                                {
                                    _passwords[authority] = given.Secret;
                                }

                                break;
                            case Declined:
                                return new ConnectRefused(UnavailableReason.AuthenticationFailed);
                            case Cancelled:
                                return new Cancelled();
                        }

                        break;

                    default:
                        throw new InvalidOperationException("Unknown attempt outcome.");
                }
            }
            finally
            {
                foreach (PrivateKeyFile key in keys)
                {
                    key.Dispose();
                }
            }
        }

        return new ConnectRefused(UnavailableReason.AuthenticationFailed);
    }

    private static string? Next(List<string> locked, HashSet<string> asked)
    {
        foreach (string file in locked)
        {
            if (!asked.Contains(file))
            {
                return file;
            }
        }

        return null;
    }

    private void Forget(VfsAuthority authority)
    {
        lock (_lock)
        {
            _passwords.Remove(authority);
        }
    }

    private async Task<Attempt> AttemptAsync(
        VfsAuthority authority,
        HostKeys known,
        byte[]? accepted,
        List<PrivateKeyFile> keys,
        CancellationToken cancellationToken)
    {
        string? password;
        lock (_lock)
        {
            _passwords.TryGetValue(authority, out password);
        }

        var info = new ConnectionInfo(authority.Host, authority.Port, authority.User, Methods(authority.User, keys, password)) { Timeout = ConnectTimeout };
        Restrict(info, known.KnownTypes);
        var seen = new Offer();

#pragma warning disable CA2000 // On success the client passes to the caller; on every failure it is disposed here.
        var client = new SftpClient(info);
#pragma warning restore CA2000
        // Always handled: SSH.NET's default is to trust any key (docs/adr/0021).
        client.HostKeyReceived += (_, e) =>
        {
            seen.Key = e.HostKey;
            seen.Fingerprint = e.FingerPrintSHA256;
            seen.Verdict = accepted is not null && e.HostKey.AsSpan().SequenceEqual(accepted) ? HostKeyVerdict.Trusted : known.Judge(e.HostKey);
            e.CanTrust = seen.Verdict == HostKeyVerdict.Trusted;
        };

        try
        {
            await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
            return new Attempt(AttemptKind.Connected, client, default, null, "");
        }
        catch (Exception exception) when (exception is SshException or SocketException or OperationCanceledException or ObjectDisposedException)
        {
            client.Dispose();
            return exception switch
            {
                OperationCanceledException => new Attempt(AttemptKind.Cancelled, null, default, null, ""),
                SshAuthenticationException => new Attempt(AttemptKind.NeedsCredentials, null, default, null, ""),
                SshConnectionException when seen.Key is not null => seen.Verdict switch
                {
                    HostKeyVerdict.Unknown => new Attempt(AttemptKind.UnknownHostKey, null, default, seen.Key, seen.Fingerprint),
                    HostKeyVerdict.Changed or HostKeyVerdict.Revoked => new Attempt(AttemptKind.Refused, null, UnavailableReason.HostKeyChanged, null, ""),
                    // Trusted, and the handshake failed after it: the connection itself went wrong.
                    _ => new Attempt(AttemptKind.Refused, null, UnavailableReason.Unreachable, null, ""),
                },
                // Asked only for the known key types and offered none: the server has none of them, which is a
                // changed key whatever its type (docs/adr/0021).
                SshConnectionException when known.KnownTypes.Count > 0 && IsNegotiationFailure(exception) =>
                    new Attempt(AttemptKind.Refused, null, UnavailableReason.HostKeyChanged, null, ""),
                _ => new Attempt(AttemptKind.Refused, null, UnavailableReason.Unreachable, null, ""),
            };
        }
    }

    /// <summary>SSH.NET reports a failed algorithm negotiation as a connection error whose reason says so.</summary>
    private static bool IsNegotiationFailure(Exception exception) =>
        exception is SshConnectionException { DisconnectReason: DisconnectReason.KeyExchangeFailed };

    /// <summary>Password, and keyboard-interactive answered with it: many servers ask for passwords only that way.
    /// Other server questions (one-time codes) are not supported yet (docs/adr/0023).</summary>
    private static AuthenticationMethod[] Methods(string user, List<PrivateKeyFile> keys, string? password)
    {
        List<AuthenticationMethod> methods = [];
        if (keys.Count > 0)
        {
            methods.Add(new PrivateKeyAuthenticationMethod(user, [.. keys]));
        }

        if (password is not null)
        {
            methods.Add(new PasswordAuthenticationMethod(user, password));
            var interactive = new KeyboardInteractiveAuthenticationMethod(user);
            interactive.AuthenticationPrompt += (_, e) =>
            {
                foreach (AuthenticationPrompt prompt in e.Prompts)
                {
                    if (!prompt.IsEchoed)
                    {
                        prompt.Response = password;
                    }
                }
            };
            methods.Add(interactive);
        }

        if (methods.Count == 0)
        {
            methods.Add(new NoneAuthenticationMethod(user));   // only to learn that credentials are needed
        }

        return [.. methods];
    }

    /// <summary>Offers only the host key algorithms for the key types already known for this server.</summary>
    private static void Restrict(ConnectionInfo info, IReadOnlyList<string> knownTypes)
    {
        if (knownTypes.Count == 0)
        {
            return;
        }

        List<string> unknown = [];
        foreach (string algorithm in info.HostKeyAlgorithms.Keys)
        {
            if (!knownTypes.Contains(KeyTypeOf(algorithm)))
            {
                unknown.Add(algorithm);
            }
        }

        foreach (string algorithm in unknown)
        {
            info.HostKeyAlgorithms.Remove(algorithm);
        }
    }

    /// <summary>RSA keys sign with several algorithms; certificates are not supported.</summary>
    private static string KeyTypeOf(string algorithm) =>
        algorithm is "rsa-sha2-256" or "rsa-sha2-512" ? "ssh-rsa"
        : algorithm.Contains("-cert-", StringComparison.Ordinal) ? algorithm + " (certificate)"
        : algorithm;

    private enum AttemptKind
    {
        Connected,
        Refused,
        Cancelled,
        UnknownHostKey,
        NeedsCredentials,
    }

    /// <summary>What the handshake offered, written by SSH.NET's event.</summary>
    private sealed class Offer
    {
        public byte[]? Key { get; set; }

        public string Fingerprint { get; set; } = "";

        public HostKeyVerdict Verdict { get; set; } = HostKeyVerdict.Unknown;
    }

    private readonly record struct Attempt(AttemptKind Kind, SftpClient? Client, UnavailableReason Reason, byte[]? HostKey, string Fingerprint);
}

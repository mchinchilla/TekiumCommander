namespace Tekium.Commander.Abstractions.Prompts;

/// <summary>Which secret a <see cref="SecretQuestion"/> asks for.</summary>
public enum SecretKind
{
    /// <summary>The account's password.</summary>
    Password,

    /// <summary>The passphrase of a private key file.</summary>
    KeyPassphrase,

    /// <summary>An answer to a prompt the server sent (keyboard-interactive), such as a one-time code.</summary>
    ServerPrompt,
}

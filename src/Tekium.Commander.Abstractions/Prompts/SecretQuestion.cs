namespace Tekium.Commander.Abstractions.Prompts;

/// <summary>A secret the module needs to sign in.</summary>
/// <param name="Authority">The server.</param>
/// <param name="Kind">What is asked.</param>
/// <param name="Detail">
/// For <see cref="SecretKind.KeyPassphrase"/>, the key file's path; for <see cref="SecretKind.ServerPrompt"/>, the
/// server's own words, untrusted: the host strips control characters and shows them as coming from the server. Null
/// for <see cref="SecretKind.Password"/>.
/// </param>
public readonly record struct SecretQuestion(VfsAuthority Authority, SecretKind Kind, string? Detail)
{
    /// <summary>The last answer to this question was not accepted: the host says so, and the user types it again.
    /// Since contract 0.6.</summary>
    public bool Retry { get; init; }
}

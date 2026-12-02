namespace Tekium.Commander.Abstractions.Prompts;

/// <summary>
/// Questions a module asks the user. Typed, so the host words them from its own catalog and the module passes no
/// text to show (invariant 8). Callable from any thread; the host shows one question at a time. Cancelling the token
/// closes the question (docs/adr/0022).
/// </summary>
public interface IUserPrompts
{
    /// <summary>Whether to trust a server key that is not known yet. A changed key is never asked about: it is refused.</summary>
    /// <param name="question">The server and its key.</param>
    /// <param name="cancellationToken">Closes the question; the answer is then <c>Cancelled</c>.</param>
    /// <returns>Trusted (once or always), declined, or cancelled.</returns>
    ValueTask<HostKeyAnswer> AskHostKeyAsync(HostKeyQuestion question, CancellationToken cancellationToken);

    /// <summary>A password, a key's passphrase, or the answer to the server's own prompt.</summary>
    /// <param name="question">What is asked, and for which server.</param>
    /// <param name="cancellationToken">Closes the question; the answer is then <c>Cancelled</c>.</param>
    /// <returns>The secret, declined, or cancelled.</returns>
    ValueTask<SecretAnswer> AskSecretAsync(SecretQuestion question, CancellationToken cancellationToken);
}

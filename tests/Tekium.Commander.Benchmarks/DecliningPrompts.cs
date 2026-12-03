using Tekium.Commander.Abstractions.Prompts;

namespace Tekium.Commander.Benchmarks;

/// <summary>The benchmark's server key is known and its key file unencrypted: a question would be a setup bug.</summary>
internal sealed class DecliningPrompts : IUserPrompts
{
    public ValueTask<HostKeyAnswer> AskHostKeyAsync(HostKeyQuestion question, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("The benchmark was asked about the host key: known_hosts setup is wrong.");

    public ValueTask<SecretAnswer> AskSecretAsync(SecretQuestion question, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("The benchmark was asked for a secret: key setup is wrong.");
}

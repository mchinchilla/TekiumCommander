using Tekium.Commander.Abstractions.Prompts;

namespace Tekium.Commander.Plugin.Sftp.Tests;

/// <summary>Answers the plugin's questions from a script and records them. An unscripted question is declined.</summary>
internal sealed class ScriptedPrompts : IUserPrompts
{
    public Queue<HostKeyAnswer> HostKeys { get; } = new();

    public Queue<SecretAnswer> Secrets { get; } = new();

    public List<string> Asked { get; } = [];

    /// <summary>Runs while a host key question is open, before it is answered.</summary>
    public Action? WhileAskingHostKey { get; set; }

    public ValueTask<HostKeyAnswer> AskHostKeyAsync(HostKeyQuestion question, CancellationToken cancellationToken)
    {
        Asked.Add($"host {question.Algorithm} {question.Fingerprint}");
        WhileAskingHostKey?.Invoke();
        return ValueTask.FromResult(HostKeys.TryDequeue(out HostKeyAnswer answer) ? answer : new Declined());
    }

    public ValueTask<SecretAnswer> AskSecretAsync(SecretQuestion question, CancellationToken cancellationToken)
    {
        Asked.Add((question.Detail is null ? $"secret {question.Kind}" : $"secret {question.Kind} {Path.GetFileName(question.Detail)}") + (question.Retry ? " again" : ""));
        return ValueTask.FromResult(Secrets.TryDequeue(out SecretAnswer answer) ? answer : new Declined());
    }
}

namespace Tekium.Commander.Abstractions.Prompts;

/// <summary>The secret the user typed. The module keeps it in memory at most, never on disk (docs/adr/0021).</summary>
/// <param name="Secret">As typed.</param>
public readonly record struct SecretGiven(string Secret)
{
    /// <summary>Never the secret: a record prints its members, and this one could end up in a log or a test failure.</summary>
    /// <returns>The type's name alone.</returns>
    public override string ToString() => nameof(SecretGiven);
}

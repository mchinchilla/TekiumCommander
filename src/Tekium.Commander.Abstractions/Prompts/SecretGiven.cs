namespace Tekium.Commander.Abstractions.Prompts;

/// <summary>The secret the user typed. The module keeps it in memory at most, never on disk (docs/adr/0021).</summary>
/// <param name="Secret">As typed.</param>
public readonly record struct SecretGiven(string Secret);

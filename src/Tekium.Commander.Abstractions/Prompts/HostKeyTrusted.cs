namespace Tekium.Commander.Abstractions.Prompts;

/// <summary>The user trusts the key.</summary>
/// <param name="Remember">Also in later sessions: the module stores it in its own known-hosts file.</param>
public readonly record struct HostKeyTrusted(bool Remember);

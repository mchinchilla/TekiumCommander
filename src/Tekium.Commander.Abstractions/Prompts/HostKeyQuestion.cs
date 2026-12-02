namespace Tekium.Commander.Abstractions.Prompts;

/// <summary>A server offered a key nobody has trusted yet.</summary>
/// <param name="Authority">The server.</param>
/// <param name="Algorithm">Key algorithm as SSH names it, e.g. <c>ssh-ed25519</c>. Data, never translated.</param>
/// <param name="Fingerprint">The key's fingerprint as OpenSSH shows it, e.g. <c>SHA256:…</c>. Data, never translated.</param>
public readonly record struct HostKeyQuestion(VfsAuthority Authority, string Algorithm, string Fingerprint);

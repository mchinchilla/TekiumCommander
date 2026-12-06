namespace Tekium.Commander.Plugin.Sftp.Config;

/// <summary>What <c>~/.ssh/config</c> says for one host name, the way <c>ssh -G</c> resolves it (docs/adr/0052).</summary>
/// <param name="HostName">The server to reach: <c>HostName</c>, or the name itself.</param>
/// <param name="User">The account: <c>User</c>, or the local user.</param>
/// <param name="Port">The port: <c>Port</c>, or the default.</param>
/// <param name="IdentityFiles">Every <c>IdentityFile</c> that applies, in order, expanded; empty when none does.</param>
/// <param name="IdentitiesOnly">Only those files sign in, not the agent's other keys.</param>
/// <param name="NeedsProxy">A <c>ProxyJump</c> or <c>ProxyCommand</c> applies: this plugin cannot reach it directly.</param>
internal sealed record SshHostOptions(string HostName, string User, int Port, IReadOnlyList<string> IdentityFiles, bool IdentitiesOnly, bool NeedsProxy);

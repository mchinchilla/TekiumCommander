namespace Tekium.Commander.Plugin.Sftp.Config;

/// <summary>Reading <c>~/.ssh/config</c>: the config (empty when there is no file), or why not.</summary>
internal union SshConfigRead(SshConfig, SshConfigUnreadable);

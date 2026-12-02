namespace Tekium.Commander.Plugin.Sftp.Trust;

/// <summary>A known keys file exists but cannot be read; nothing is trusted, and nothing asked.</summary>
internal readonly record struct KnownHostsUnreadable(string Path);

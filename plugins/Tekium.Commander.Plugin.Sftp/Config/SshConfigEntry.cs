namespace Tekium.Commander.Plugin.Sftp.Config;

/// <summary>One setting line: its keyword in uppercase (keywords ignore case), its values, and the block it is under (none: every host).</summary>
internal sealed record SshConfigEntry(string Keyword, IReadOnlyList<string> Values, SshConfigBlock? Block);

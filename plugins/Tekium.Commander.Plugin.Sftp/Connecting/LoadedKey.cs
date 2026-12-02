using Renci.SshNet;

namespace Tekium.Commander.Plugin.Sftp.Connecting;

/// <summary>A key file that loaded, and where it came from.</summary>
internal readonly record struct LoadedKey(string File, PrivateKeyFile Key);

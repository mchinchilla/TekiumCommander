using Renci.SshNet;

namespace Tekium.Commander.Plugin.Sftp.Sessions;

/// <summary>A connected, authenticated client, shared by every call to its server.</summary>
internal readonly record struct Connected(SftpClient Client);

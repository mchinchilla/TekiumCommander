namespace Tekium.Commander.Plugin.Sftp.Trust;

/// <summary>The accepted key could not be written, or there is nowhere to write it (empty path): trusted for this
/// session only.</summary>
internal readonly record struct KeyNotSaved(string Path);

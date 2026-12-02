using System.Text;
using Tekium.Commander.Abstractions;

namespace Tekium.Commander.Plugin.Sftp.Trust;

/// <summary>
/// The known keys (docs/adr/0021): OpenSSH's files, only ever read, and our own file of keys the user accepted. Read
/// again on every connection, so an edit by hand counts at once.
/// </summary>
internal sealed class HostKeyStore(IReadOnlyList<string> openSshFiles, string? ownFile)
{
    private readonly Lock _writing = new();

    /// <returns>When a file that exists cannot be read, nothing is trusted and nothing is asked either: that file
    /// might hold the very key that would refuse the server.</returns>
    public HostKeysLookup Lookup(VfsAuthority authority)
    {
        List<KnownHosts> files = [];
        foreach (string path in ownFile is null ? openSshFiles : [.. openSshFiles, ownFile])
        {
            try
            {
                files.Add(KnownHosts.Parse(File.ReadAllText(path)));
            }
            catch (FileNotFoundException)
            {
                // Not there is the same as empty.
            }
            catch (DirectoryNotFoundException)
            {
                // Not there is the same as empty.
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return new KnownHostsUnreadable(path);
            }
        }

        return KnownHosts.Lookup(files, authority);
    }

    /// <summary>Adds an accepted key to our own file: written whole to a temporary file, readable only by the user,
    /// then renamed over the old one, so a crash never leaves it half written.</summary>
    public RememberResult Remember(VfsAuthority authority, ReadOnlySpan<byte> key)
    {
        ArgumentNullException.ThrowIfNull(authority);
        if (ownFile is null || KnownHosts.TypeOf(key) is not { } type)
        {
            return new KeyNotSaved("");   // no storage folder: nowhere to keep it
        }

        string line = $"{KnownHosts.NameOf(authority)} {type} {Convert.ToBase64String(key)}\n";
        lock (_writing)
        {
            string temporary = ownFile + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(ownFile)!);
                string existing = File.Exists(ownFile) ? File.ReadAllText(ownFile) : "";
                var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
                if (!OperatingSystem.IsWindows())
                {
                    options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
                }

                using (var stream = new FileStream(temporary, options))
                {
                    stream.Write(Encoding.UTF8.GetBytes(existing + line));
                    stream.Flush(flushToDisk: true);
                }

                File.Move(temporary, ownFile, overwrite: true);
                return new KeySaved();
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return new KeyNotSaved(ownFile);
            }
        }
    }
}

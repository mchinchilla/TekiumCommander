using Renci.SshNet;
using Renci.SshNet.Common;
using Renci.SshNet.Sftp;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Plugin.Sftp.Files;

/// <summary>
/// An entry seen without following its last link. SSH.NET has no such call: every path it takes is first resolved
/// with the server's realpath, which follows links (docs/adr/0023). So a path that resolves to something else under the
/// same folder is a link, and only then is the folder listed to see the link itself. <see cref="Own"/> is then the
/// listed entry, whose own calls act on the link: the only safe way to delete or move one through SSH.NET.
/// </summary>
/// <param name="Own">The entry itself: a link stays a link.</param>
/// <param name="IsLink">Whether it is a symbolic link.</param>
/// <param name="LinkToDirectory">Whether the link leads to a folder.</param>
internal readonly record struct SftpEntry(ISftpFile Own, bool IsLink, bool LinkToDirectory)
{
    public bool IsDirectory => !IsLink && Own.IsDirectory;

    /// <summary>
    /// Costs: 2 requests for a path without links, 1 more when a link is above it, and a listing of the folder when
    /// the path is itself a link or is missing.
    /// </summary>
    /// <returns>Null when nothing is there.</returns>
    public static async Task<SftpEntry?> ProbeAsync(SftpClient client, string path, CancellationToken cancellationToken)
    {
        ISftpFile followed;
        try
        {
            followed = await client.GetAsync(path, cancellationToken).ConfigureAwait(false);
        }
        catch (SftpPathNotFoundException)
        {
            // Nothing there, or a link to nothing: OpenSSH's realpath turns the link into its missing target, and every
            // SSH.NET call resolves first (Exists too). Only the folder's listing tells them apart.
            return await ListedAsync(client, path, toDirectory: false, cancellationToken).ConfigureAwait(false);
        }

        if (followed.FullName == path || RemotePaths.Parent(path) is not { } parent)
        {
            return new SftpEntry(followed, IsLink: false, LinkToDirectory: false);
        }

        // The path went through a link somewhere. If its folder resolves to the same place, the link was above it.
        string name = RemotePaths.Name(path);
        ISftpFile folder = await client.GetAsync(parent, cancellationToken).ConfigureAwait(false);
        if (RemotePaths.Join(folder.FullName, name) == followed.FullName)
        {
            return new SftpEntry(followed, IsLink: false, LinkToDirectory: false);
        }

        return await ListedAsync(client, path, followed.IsDirectory, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The entry as its folder lists it: the link itself. Null when it is not there.</summary>
    private static async Task<SftpEntry?> ListedAsync(SftpClient client, string path, bool toDirectory, CancellationToken cancellationToken)
    {
        string name = RemotePaths.Name(path);
        await foreach (ISftpFile entry in client.ListDirectoryAsync(RemotePaths.Parent(path) ?? "/", cancellationToken).ConfigureAwait(false))
        {
            if (entry.Name == name)
            {
                return new SftpEntry(entry, entry.IsSymbolicLink, entry.IsSymbolicLink && toDirectory);
            }
        }

        return null;
    }

    public EntrySnapshot Snapshot(VfsPath path) => new(
        path,
        Kind(Own, IsLink),
        Traits(RemotePaths.Name(path.Path), LinkToDirectory),
        Own.Length,
        Own.LastWriteTimeUtc.Ticks,
        Mode(Own.Attributes),
        null);

    public static FileEntryKind Kind(ISftpFile entry, bool isLink) =>
        isLink ? FileEntryKind.SymbolicLink
        : entry.IsDirectory ? FileEntryKind.Directory
        : entry.IsRegularFile ? FileEntryKind.File
        : FileEntryKind.Other;

    public static FileEntryAttributes Traits(ReadOnlySpan<char> name, bool linkToDirectory) =>
        (name.Length > 0 && name[0] == '.' ? FileEntryAttributes.Hidden : FileEntryAttributes.None)
        | (linkToDirectory ? FileEntryAttributes.LinkToDirectory : FileEntryAttributes.None);

    /// <summary>The permission bits, rebuilt: SSH.NET only exposes them one by one.</summary>
    public static int Mode(SftpFileAttributes a)
    {
        ArgumentNullException.ThrowIfNull(a);
        return (a.IsUIDBitSet ? 0b100_000_000_000 : 0)
            | (a.IsGroupIDBitSet ? 0b010_000_000_000 : 0)
            | (a.IsStickyBitSet ? 0b001_000_000_000 : 0)
            | (a.OwnerCanRead ? 0b100_000_000 : 0)
            | (a.OwnerCanWrite ? 0b010_000_000 : 0)
            | (a.OwnerCanExecute ? 0b001_000_000 : 0)
            | (a.GroupCanRead ? 0b000_100_000 : 0)
            | (a.GroupCanWrite ? 0b000_010_000 : 0)
            | (a.GroupCanExecute ? 0b000_001_000 : 0)
            | (a.OthersCanRead ? 0b000_000_100 : 0)
            | (a.OthersCanWrite ? 0b000_000_010 : 0)
            | (a.OthersCanExecute ? 0b000_000_001 : 0);
    }

    /// <summary>The inverse of <see cref="Mode"/>.</summary>
    public static void SetMode(SftpFileAttributes a, int mode)
    {
        ArgumentNullException.ThrowIfNull(a);
        a.IsUIDBitSet = (mode & 0b100_000_000_000) != 0;
        a.IsGroupIDBitSet = (mode & 0b010_000_000_000) != 0;
        a.IsStickyBitSet = (mode & 0b001_000_000_000) != 0;
        a.OwnerCanRead = (mode & 0b100_000_000) != 0;
        a.OwnerCanWrite = (mode & 0b010_000_000) != 0;
        a.OwnerCanExecute = (mode & 0b001_000_000) != 0;
        a.GroupCanRead = (mode & 0b000_100_000) != 0;
        a.GroupCanWrite = (mode & 0b000_010_000) != 0;
        a.GroupCanExecute = (mode & 0b000_001_000) != 0;
        a.OthersCanRead = (mode & 0b000_000_100) != 0;
        a.OthersCanWrite = (mode & 0b000_000_010) != 0;
        a.OthersCanExecute = (mode & 0b000_000_001) != 0;
    }
}

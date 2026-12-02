using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.FileSystem.Interop;

namespace Tekium.Commander.FileSystem.Files;

/// <summary>
/// The freedesktop.org trash (Trash spec 1.0), shared with the desktop's file manager. An entry on the home trash's
/// device goes to the home trash; any other to its mount's <c>.Trash/$uid</c> (only if <c>.Trash</c> is a real folder
/// with the sticky bit) or <c>.Trash-$uid</c>. The <c>.trashinfo</c> is created first, atomically, and reserves the name;
/// then the entry is renamed in without replacing. Never copies across devices: no trash there is <see cref="NoTrash"/>.
/// </summary>
internal sealed class FreedesktopTrash(ILocalFiles files, string homeTrash) : ILocalTrash
{
    private const int OwnerOnly = 0x1C0;   // 0700, as the spec asks for trash folders
    private const int Sticky = 0x200;      // S_ISVTX

    /// <summary><c>$XDG_DATA_HOME/Trash</c>, by default <c>~/.local/share/Trash</c>.</summary>
    public static string HomeTrashPath()
    {
        string? data = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        if (string.IsNullOrEmpty(data) || !Path.IsPathRooted(data))
        {
            data = Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
        }

        return Path.Join(data, "Trash");
    }

    public async ValueTask<TrashResult> TrashAsync(VfsPath path, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return new Cancelled();
        }

        StatResult stat = files.Stat(path);
        if (stat.Value is not Found { Entry: var entry })
        {
            return stat switch
            {
                Found => new Failed(path, 0),
                NotFound notFound => notFound,
                Denied denied => denied,
                Unreadable => new Failed(path, 0),   // the local stat never reads content
                Unavailable => new Failed(path, 0),   // the local disk is never out of reach
                Failed failed => failed,
                Cancelled cancelled => cancelled,
            };
        }

        ulong device = entry.Identity?.Volume ?? 0;
        (string? trash, string? topdir) = TrashFor(path.Path, device);
        if (trash is null)
        {
            return new NoTrash(path);
        }

        string filesFolder = Path.Join(trash, "files");
        string infoFolder = Path.Join(trash, "info");
        if (!EnsureFolder(filesFolder) || !EnsureFolder(infoFolder))
        {
            return new NoTrash(path);
        }

        string original = topdir is null ? path.Path : Path.GetRelativePath(topdir, path.Path);
        string name = Path.GetFileName(path.Path);
        for (int attempt = 1; attempt < 10_000; attempt++)
        {
            string trashName = attempt == 1 ? name : string.Create(CultureInfo.InvariantCulture, $"{name}.{attempt}");
            VfsPath info = VfsPath.Local(Path.Join(infoFolder, trashName + ".trashinfo"));
            (bool reserved, TrashResult? failure) = await ReserveAsync(info, original, path, cancellationToken).ConfigureAwait(false);
            if (failure is { } stop)
            {
                return stop;
            }

            if (!reserved)
            {
                continue;   // the name is taken in info/: next name
            }

            VfsPath inTrash = VfsPath.Local(Path.Join(filesFolder, trashName));
            RenameResult moved = files.Rename(path, inTrash, RenameMode.NoReplace);
            if (moved.Value is Renamed)
            {
                return new Trashed(new TrashedEntry(path, inTrash.Path));
            }

            files.Delete(info);
            TrashResult? outcome = moved switch
            {
                Renamed => null,
                AlreadyExists => null,   // an orphan in files/ without its info: next name
                CrossDevice => new NoTrash(path),
                NotFound notFound => notFound,
                Denied denied => denied,
                Locked locked => locked,
                InvalidName => new Failed(path, 0),
                Unavailable => new Failed(path, 0),   // the local disk is never out of reach
                Failed failed => failed,
                Cancelled cancelled => cancelled,
            };
            if (outcome is { } done)
            {
                return done;
            }
        }

        return new Failed(path, 0);
    }

    public ValueTask<RestoreResult> RestoreAsync(TrashedEntry entry, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult<RestoreResult>(new Cancelled());
        }

        RestoreResult restored = TrashRestore.MoveBack(files, entry);
        if (restored.Value is Restored)
        {
            // trash/files/NAME -> trash/info/NAME.trashinfo
            string trash = Path.GetDirectoryName(Path.GetDirectoryName(entry.Token)!)!;
            files.Delete(VfsPath.Local(Path.Join(trash, "info", Path.GetFileName(entry.Token) + ".trashinfo")));
        }

        return ValueTask.FromResult(restored);
    }

    /// <summary>Creates the .trashinfo without replacing: reserved, the name is taken (neither), or a failure.</summary>
    private async ValueTask<(bool Reserved, TrashResult? Failure)> ReserveAsync(VfsPath info, string original, VfsPath path, CancellationToken cancellationToken)
    {
        CreateFileResult created = files.CreateFile(info);
        if (created.Value is not FileCreated { Handle: var handle })
        {
            return created switch
            {
                FileCreated => (false, new Failed(path, 0)),
                AlreadyExists => (false, null),
                NotFound or Denied or Locked or InvalidName or NoSpace => (false, new NoTrash(path)),
                Unavailable => (false, new Failed(path, 0)),   // the local disk is never out of reach
                Failed failed => (false, failed),
                Cancelled cancelled => (false, cancelled),
            };
        }

        await using (handle.ConfigureAwait(false))
        {
            string text = string.Create(
                CultureInfo.InvariantCulture,
                $"[Trash Info]\nPath={Escape(original)}\nDeletionDate={DateTime.Now:yyyy-MM-ddTHH:mm:ss}\n");
            var snapshot = new EntrySnapshot(info, FileEntryKind.File, FileEntryAttributes.None, 0, DateTime.UtcNow.Ticks, 0x180, null);
            if ((await handle.WriteAsync(Encoding.UTF8.GetBytes(text), cancellationToken).ConfigureAwait(false)).Value is Written
                && (await handle.CommitAsync(snapshot, cancellationToken).ConfigureAwait(false)).Value is Committed)
            {
                return (true, null);
            }
        }

        files.Delete(info);
        return (false, new NoTrash(path));
    }

    /// <summary>The trash folder for an entry on <paramref name="device"/>, and the mount it belongs to (null for home).</summary>
    private (string? Trash, string? Topdir) TrashFor(string path, ulong device)
    {
        if (EnsureFolder(homeTrash) && DeviceOf(homeTrash) == device)
        {
            return (homeTrash, null);
        }

        string topdir = MountOf(path, device);
        string uid = LibC.GetUserId().ToString(CultureInfo.InvariantCulture);
        string shared = Path.Join(topdir, ".Trash");
        if (files.Stat(VfsPath.Local(shared)).Value is Found { Entry: { Kind: FileEntryKind.Directory, UnixMode: int mode } } && (mode & Sticky) != 0)
        {
            string mine = Path.Join(shared, uid);
            if (EnsureFolder(mine) && DeviceOf(mine) == device)
            {
                return (mine, topdir);
            }
        }

        string own = Path.Join(topdir, ".Trash-" + uid);
        return EnsureFolder(own) && DeviceOf(own) == device ? (own, topdir) : (null, null);
    }

    /// <summary>The highest folder above <paramref name="path"/> still on <paramref name="device"/>: its mount point.</summary>
    private string MountOf(string path, ulong device)
    {
        string current = Path.GetDirectoryName(path) ?? "/";
        while (Path.GetDirectoryName(current) is { } parent && DeviceOf(parent) == device)
        {
            current = parent;
        }

        return current;
    }

    private ulong? DeviceOf(string path) =>
        files.Stat(VfsPath.Local(path)).Value is Found { Entry.Identity: { } identity } ? identity.Volume : null;

    /// <summary>A real folder (not a link) at the path, created owner-only with its parents if missing.</summary>
    private bool EnsureFolder(string path)
    {
        if (files.Stat(VfsPath.Local(path)).Value is Found { Entry.Kind: var kind })
        {
            return kind == FileEntryKind.Directory;
        }

        string? parent = Path.GetDirectoryName(path);
        if (parent is not null && parent != path && !EnsureFolder(parent))
        {
            return false;
        }

        return LibC.MakeDirectory(path, OwnerOnly) == 0 || Marshal.GetLastPInvokeError() == UnixConstants.ErrorExists;
    }

    /// <summary>Percent-encodes as RFC 2396 URLs do, byte by byte, keeping '/'.</summary>
    private static string Escape(string path)
    {
        const string Unreserved = "-_.!~*'()/";
        var text = new StringBuilder(path.Length);
        foreach (byte b in Encoding.UTF8.GetBytes(path))
        {
            if (char.IsAsciiLetterOrDigit((char)b) || Unreserved.Contains((char)b, StringComparison.Ordinal))
            {
                text.Append((char)b);
            }
            else
            {
                text.Append(CultureInfo.InvariantCulture, $"%{b:X2}");
            }
        }

        return text.ToString();
    }
}

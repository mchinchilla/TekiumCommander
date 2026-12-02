using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.FileSystem.Interop;

namespace Tekium.Commander.FileSystem.Files;

/// <summary>
/// macOS and Linux file operations over libc (docs/adr/0013). Atomic no-replace comes from <c>renamex_np</c> or
/// <c>renameat2</c>; where a volume lacks it (macOS on FAT and exFAT), a file tries <c>link</c> + <c>unlink</c> and then,
/// like a folder, a reservation of the name: a no-replace rename never degrades into one that replaces.
/// </summary>
internal sealed class UnixFiles : ILocalFiles
{
    private const int NewDirectoryMode = 0x1FF;   // 0777, narrowed by the umask

    private static readonly bool Arm64 = RuntimeInformation.ProcessArchitecture == Architecture.Arm64;

    public StatResult Stat(VfsPath path)
    {
        Span<byte> buffer = stackalloc byte[UnixConstants.LinuxStatxSize];
        if (!TryStat(path.Path, buffer, out int error))
        {
            return NativeErrors.Classify(error) switch
            {
                NativeError.NotFound or NativeError.NotADirectory => new NotFound(path),
                NativeError.Denied => new Denied(path),
                _ => new Failed(path, error),
            };
        }

        return new Found(Snapshot(path, buffer));
    }

    public ResolveResult Resolve(VfsPath path)
    {
        const int PathMax = 4096;   // Linux; macOS needs 1024
        Span<byte> resolved = stackalloc byte[PathMax];
        nint result = UnixConstants.IsMac ? LibC.RealPathMac(path.Path, resolved) : LibC.RealPathLinux(path.Path, resolved);
        if (result != 0)
        {
            int end = resolved.IndexOf((byte)0);
            return new Resolved(VfsPath.Local(Encoding.UTF8.GetString(resolved[..end])));
        }

        int error = Marshal.GetLastPInvokeError();
        return NativeErrors.Classify(error) switch
        {
            NativeError.NotFound or NativeError.NotADirectory => new NotFound(path),
            NativeError.Denied => new Denied(path),
            _ => new Failed(path, error),
        };
    }

    public OpenReadResult OpenRead(VfsPath path)
    {
        StatResult stat = Stat(path);
        if (stat.Value is not Found { Entry.Kind: FileEntryKind.File })
        {
            return stat switch
            {
                Found => new NotAFile(path),
                NotFound notFound => notFound,
                Denied denied => denied,
                Unreadable unreadable => unreadable,
                Unavailable unavailable => unavailable,
                Failed failed => failed,
                Cancelled cancelled => cancelled,
            };
        }

        int descriptor = Retry(() => LibC.Open(path.Path, UnixConstants.OpenReadOnly | UnixConstants.OpenCloseOnExec), out int error);
        if (descriptor >= 0)
        {
            // The length as opened: the end of what this descriptor sees, whatever the stat said a moment before.
            long length = LibC.LSeek(descriptor, 0, UnixConstants.SeekEnd);
            if (length < 0 || LibC.LSeek(descriptor, 0, UnixConstants.SeekSet) < 0)
            {
                int seekError = Marshal.GetLastPInvokeError();
                LibC.Close(descriptor);
                return new Failed(path, seekError);
            }

#pragma warning disable CA2000 // Ownership of the handle passes to the caller with the result.
            return new Opened(new UnixReadHandle(descriptor, path, length));
#pragma warning restore CA2000
        }

        return NativeErrors.Classify(error) switch
        {
            NativeError.NotFound or NativeError.NotADirectory => new NotFound(path),
            NativeError.Denied => new Denied(path),
            NativeError.Busy => new Locked(path, null),
            NativeError.IsADirectory => new NotAFile(path),
            _ => new Failed(path, error),
        };
    }

    public CreateFileResult CreateFile(VfsPath path)
    {
        // Owner-only until commit applies the source's mode: nobody reads a half-written file through its permissions.
        const int OwnerReadWrite = 0x180;   // 0600
        int descriptor = OpenExclusive(path.Path, OwnerReadWrite, out int error);
        if (descriptor >= 0)
        {
#pragma warning disable CA2000 // Ownership of the handle passes to the caller with the result.
            return new FileCreated(new UnixWriteHandle(descriptor, path));
#pragma warning restore CA2000
        }

        return NativeErrors.Classify(error) switch
        {
            NativeError.Exists => new AlreadyExists(path),
            NativeError.NotFound or NativeError.NotADirectory => new NotFound(path),
            NativeError.Denied => new Denied(path),
            NativeError.NoSpace => new NoSpace(path),
            NativeError.InvalidName => new InvalidName(path),
            NativeError.Busy => new Locked(path, null),
            _ => new Failed(path, error),
        };
    }

    public CreateDirectoryResult CreateDirectory(VfsPath path)
    {
        if (LibC.MakeDirectory(path.Path, NewDirectoryMode) == 0)
        {
            return new DirectoryCreated();
        }

        int error = Marshal.GetLastPInvokeError();
        return NativeErrors.Classify(error) switch
        {
            NativeError.Exists => new AlreadyExists(path),
            NativeError.NotFound or NativeError.NotADirectory => new NotFound(path),
            NativeError.Denied => new Denied(path),
            NativeError.NoSpace => new NoSpace(path),
            NativeError.InvalidName => new InvalidName(path),
            _ => new Failed(path, error),
        };
    }

    public RenameResult Rename(VfsPath source, VfsPath target, RenameMode mode)
    {
        int error;
        if (mode == RenameMode.Replace)
        {
            // rename(2) replaces an empty folder with a folder; the contract never replaces a folder.
            Span<byte> buffer = stackalloc byte[UnixConstants.LinuxStatxSize];
            if (TryStat(target.Path, buffer, out _) && Snapshot(target, buffer).Kind == FileEntryKind.Directory)
            {
                return new AlreadyExists(target);
            }

            error = LibC.Rename(source.Path, target.Path) == 0 ? 0 : Marshal.GetLastPInvokeError();
        }
        else
        {
            error = RenameNoReplace(source.Path, target.Path);
        }

        return error == 0 ? new Renamed() : RenameFailure(source, target, error);
    }

    public DeleteResult Delete(VfsPath path)
    {
        Span<byte> buffer = stackalloc byte[UnixConstants.LinuxStatxSize];
        if (!TryStat(path.Path, buffer, out int statError))
        {
            return NativeErrors.Classify(statError) switch
            {
                NativeError.NotFound or NativeError.NotADirectory => new NotFound(path),
                NativeError.Denied => new Denied(path),
                _ => new Failed(path, statError),
            };
        }

        // lstat: a link is removed with unlink, never followed into what it points to.
        bool folder = Snapshot(path, buffer).Kind == FileEntryKind.Directory;
        if ((folder ? LibC.RemoveDirectory(path.Path) : LibC.Unlink(path.Path)) == 0)
        {
            return new Deleted();
        }

        int error = Marshal.GetLastPInvokeError();
        return NativeErrors.Classify(error) switch
        {
            NativeError.NotFound => new NotFound(path),
            NativeError.NotEmpty or NativeError.Exists => new NotEmpty(path),
            NativeError.Denied => new Denied(path),
            NativeError.Busy => new Locked(path, null),
            _ => new Failed(path, error),
        };
    }

    // ---- internals ----

    private static bool TryStat(string path, Span<byte> buffer, out int error)
    {
        int result = UnixConstants.IsMac
            ? (Arm64 ? LibC.LStatArm64(path, buffer) : LibC.LStatX64(path, buffer))
            : LibC.Statx(UnixConstants.LinuxAtCurrentDirectory, path, UnixConstants.LinuxAtNoFollow, UnixConstants.LinuxStatxBasic, buffer);
        error = result == 0 ? 0 : Marshal.GetLastPInvokeError();
        return result == 0;
    }

    private static EntrySnapshot Snapshot(VfsPath path, ReadOnlySpan<byte> buffer)
    {
        int mode;
        ulong inode;
        long size;
        long ticks;
        ulong device;
        bool flaggedHidden = false;
        if (UnixConstants.IsMac)
        {
            mode = BinaryPrimitives.ReadUInt16LittleEndian(buffer[UnixConstants.MacStatMode..]);
            inode = BinaryPrimitives.ReadUInt64LittleEndian(buffer[UnixConstants.MacStatInode..]);
            size = BinaryPrimitives.ReadInt64LittleEndian(buffer[UnixConstants.MacStatSize64..]);
            ticks = UnixTime.ToTicks(
                BinaryPrimitives.ReadInt64LittleEndian(buffer[UnixConstants.MacStatModified..]),
                BinaryPrimitives.ReadInt64LittleEndian(buffer[(UnixConstants.MacStatModified + 8)..]));
            device = BinaryPrimitives.ReadUInt32LittleEndian(buffer[UnixConstants.MacStatDevice..]);
            flaggedHidden = (BinaryPrimitives.ReadUInt32LittleEndian(buffer[UnixConstants.MacStatFlags..]) & UnixConstants.MacFlagHidden) != 0;
        }
        else
        {
            mode = BinaryPrimitives.ReadUInt16LittleEndian(buffer[UnixConstants.LinuxStatxMode..]);
            inode = BinaryPrimitives.ReadUInt64LittleEndian(buffer[UnixConstants.LinuxStatxInode..]);
            size = (long)BinaryPrimitives.ReadUInt64LittleEndian(buffer[UnixConstants.LinuxStatxSize64..]);
            ticks = UnixTime.ToTicks(
                BinaryPrimitives.ReadInt64LittleEndian(buffer[UnixConstants.LinuxStatxModified..]),
                BinaryPrimitives.ReadUInt32LittleEndian(buffer[(UnixConstants.LinuxStatxModified + 8)..]));
            device = ((ulong)BinaryPrimitives.ReadUInt32LittleEndian(buffer[UnixConstants.LinuxStatxDeviceMajor..]) << 32)
                | BinaryPrimitives.ReadUInt32LittleEndian(buffer[UnixConstants.LinuxStatxDeviceMinor..]);
        }

        FileEntryKind kind = (mode & UnixConstants.TypeMask) switch
        {
            UnixConstants.TypeRegular => FileEntryKind.File,
            UnixConstants.TypeDirectory => FileEntryKind.Directory,
            UnixConstants.TypeLink => FileEntryKind.SymbolicLink,
            _ => FileEntryKind.Other,
        };
        FileEntryAttributes attributes = FileEntryAttributes.None;
        if (flaggedHidden || Path.GetFileName(path.Path.AsSpan()).StartsWith('.'))
        {
            attributes |= FileEntryAttributes.Hidden;
        }

        if ((mode & UnixConstants.OwnerWrite) == 0)
        {
            attributes |= FileEntryAttributes.ReadOnly;
        }

        return new EntrySnapshot(
            path,
            kind,
            attributes,
            kind == FileEntryKind.Directory ? 0 : size,
            ticks,
            mode & UnixConstants.PermissionBits,
            new EntryIdentity(device, inode));
    }

    /// <summary>No-replace rename, atomic in what it guarantees: an existing name is never replaced. Returns 0 or the errno.</summary>
    private static int RenameNoReplace(string source, string target)
    {
        int result = UnixConstants.IsMac
            ? LibC.RenameExtended(source, target, UnixConstants.MacRenameExclusive)
            : LibC.RenameAt2(UnixConstants.LinuxAtCurrentDirectory, source, UnixConstants.LinuxAtCurrentDirectory, target, UnixConstants.LinuxRenameNoReplace);
        if (result == 0)
        {
            return 0;
        }

        int error = Marshal.GetLastPInvokeError();
        bool unsupported = NativeErrors.Classify(error) == NativeError.Unsupported || (!UnixConstants.IsMac && error == UnixConstants.ErrorInvalid);
        if (!unsupported)
        {
            return error;
        }

        // The volume has no atomic no-replace rename (macOS on FAT and exFAT). Never fall back to one that replaces.
        Span<byte> buffer = stackalloc byte[UnixConstants.LinuxStatxSize];
        if (!TryStat(source, buffer, out int statError))
        {
            return statError;
        }

        bool folder = Snapshot(VfsPath.Local(source), buffer).Kind == FileEntryKind.Directory;
        if (!folder)
        {
            // link fails if the name is taken, atomically, and leaves nothing behind. FAT has no links.
            if (LibC.Link(source, target) == 0)
            {
                if (LibC.Unlink(source) == 0)
                {
                    return 0;
                }

                int unlinkError = Marshal.GetLastPInvokeError();
                LibC.Unlink(target);   // back to where we started: one name, the source's
                return unlinkError;
            }

            int linkError = Marshal.GetLastPInvokeError();
            if (NativeErrors.Classify(linkError) == NativeError.Exists)
            {
                return linkError;
            }
        }

        return RenameOverReservation(source, target, folder);
    }

    /// <summary>
    /// Reserves the name with an atomic create-new (an empty file, or an empty folder), then renames over the reservation,
    /// which rename(2) replaces. The reservation is what decides a conflict, atomically. The price (docs/adr/0013, user's
    /// decision): a crash between the two steps leaves an empty entry under the real name, never partial content.
    /// </summary>
    private static int RenameOverReservation(string source, string target, bool folder)
    {
        // Owner-only; the rename then brings the source's own mode.
        int reserveError = 0;
        bool reserved;
        if (folder)
        {
            reserved = LibC.MakeDirectory(target, 0x1C0) == 0;   // 0700
            reserveError = reserved ? 0 : Marshal.GetLastPInvokeError();
        }
        else
        {
            int descriptor = OpenExclusive(target, 0x180, out reserveError);   // 0600
            reserved = descriptor >= 0;
            if (reserved)
            {
                LibC.Close(descriptor);
            }
        }

        if (!reserved)
        {
            return reserveError;
        }

        Span<byte> buffer = stackalloc byte[UnixConstants.LinuxStatxSize];
        EntryIdentity? reservation = TryStat(target, buffer, out _) ? Snapshot(VfsPath.Local(target), buffer).Identity : null;
        if (LibC.Rename(source, target) == 0)
        {
            return 0;
        }

        int error = Marshal.GetLastPInvokeError();

        // Remove the reservation only while it is still ours and still empty: rmdir refuses a folder with content.
        if (TryStat(target, buffer, out _))
        {
            EntrySnapshot now = Snapshot(VfsPath.Local(target), buffer);
            if (now.Identity == reservation && (folder || now.Size == 0))
            {
                _ = folder ? LibC.RemoveDirectory(target) : LibC.Unlink(target);
            }
        }

        return error;
    }

    /// <summary>open(O_CREAT|O_EXCL) with a mode. Returns the descriptor, or -1 with the errno.</summary>
    private static int OpenExclusive(string path, int mode, out int error)
    {
        int flags = UnixConstants.OpenWriteOnly | UnixConstants.OpenCreate | UnixConstants.OpenExclusive | UnixConstants.OpenCloseOnExec;
        return UnixConstants.IsMac && Arm64
            ? Retry(() => LibC.OpenWithModeAppleArm64(path, flags, 0, 0, 0, 0, 0, 0, mode), out error)
            : Retry(() => LibC.OpenWithMode(path, flags, mode), out error);
    }

    private static RenameResult RenameFailure(VfsPath source, VfsPath target, int error) => NativeErrors.Classify(error) switch
    {
        NativeError.Exists or NativeError.NotEmpty => new AlreadyExists(target),
        NativeError.CrossDevice => new CrossDevice(),
        NativeError.NotFound or NativeError.NotADirectory => new NotFound(source),
        NativeError.Denied => new Denied(source),
        NativeError.Busy => new Locked(source, null),
        NativeError.InvalidName => new InvalidName(target),
        _ => new Failed(source, error),
    };

    private static int Retry(Func<int> call, out int error)
    {
        while (true)
        {
            int result = call();
            if (result >= 0)
            {
                error = 0;
                return result;
            }

            error = Marshal.GetLastPInvokeError();
            if (NativeErrors.Classify(error) != NativeError.Interrupted)
            {
                return -1;
            }
        }
    }
}

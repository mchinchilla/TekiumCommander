using System.Runtime.InteropServices;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.FileSystem.Interop;

namespace Tekium.Commander.FileSystem.Files;

/// <summary>
/// Windows file operations over Win32 (docs/adr/0013). <c>MoveFileEx</c> without <c>MOVEFILE_REPLACE_EXISTING</c> is the
/// atomic no-replace rename, and without <c>MOVEFILE_COPY_ALLOWED</c> a move across volumes fails as
/// <see cref="CrossDevice"/> instead of copying. Any reparse point is a link, as in the directory reader.
/// Never executed: unverified until CI runs on Windows.
/// </summary>
internal sealed class WindowsFiles : ILocalFiles
{
    public StatResult Stat(VfsPath path)
    {
        if (!TryInformation(path.Path, out ByHandleFileInformation information, out int error))
        {
            return NativeErrors.Classify(error) switch
            {
                NativeError.NotFound => new NotFound(path),
                NativeError.Denied => new Denied(path),
                _ => new Failed(path, error),
            };
        }

        return new Found(Snapshot(path, information));
    }

    public ResolveResult Resolve(VfsPath path)
    {
        // No OPEN_REPARSE_POINT: opening follows every link, and the handle knows the final path.
        nint handle = Kernel32.CreateFile(
            WindowsPaths.Extended(path.Path),
            Kernel32.ReadAttributes,
            Kernel32.ShareAll,
            0,
            Kernel32.OpenExisting,
            Kernel32.FlagBackupSemantics,
            0);
        if (handle == Kernel32.InvalidHandle)
        {
            int openError = Marshal.GetLastPInvokeError();
            return NativeErrors.Classify(openError) switch
            {
                NativeError.NotFound => new NotFound(path),
                NativeError.Denied => new Denied(path),
                _ => new Failed(path, openError),
            };
        }

        Span<ushort> buffer = stackalloc ushort[1024];
        uint length = Kernel32.GetFinalPathNameByHandle(handle, buffer, (uint)buffer.Length, 0);
        if (length >= buffer.Length)
        {
            buffer = new ushort[length];
            length = Kernel32.GetFinalPathNameByHandle(handle, buffer, (uint)buffer.Length, 0);
        }

        int error = length == 0 ? Marshal.GetLastPInvokeError() : 0;
        Kernel32.CloseHandle(handle);
        if (length == 0)
        {
            return new Failed(path, error);
        }

        ReadOnlySpan<char> final = MemoryMarshal.Cast<ushort, char>(buffer[..(int)length]);
        string plain = final.StartsWith(@"\\?\UNC\") ? string.Concat(@"\\", final[8..])
            : final.StartsWith(@"\\?\") ? final[4..].ToString()
            : final.ToString();
        return new Resolved(VfsPath.Local(plain));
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

        nint handle = Kernel32.CreateFile(
            WindowsPaths.Extended(path.Path),
            Kernel32.GenericRead,
            Kernel32.ShareRead,
            0,
            Kernel32.OpenExisting,
            Kernel32.FlagSequentialScan,
            0);
        if (handle != Kernel32.InvalidHandle)
        {
            if (!Kernel32.GetFileInformationByHandle(handle, out ByHandleFileInformation information))
            {
                int infoError = Marshal.GetLastPInvokeError();
                Kernel32.CloseHandle(handle);
                return new Failed(path, infoError);
            }

            long length = ((long)information.FileSizeHigh << 32) | information.FileSizeLow;
#pragma warning disable CA2000 // Ownership of the handle passes to the caller with the result.
            return new Opened(new WindowsReadHandle(handle, path, length));
#pragma warning restore CA2000
        }

        int error = Marshal.GetLastPInvokeError();
        return NativeErrors.Classify(error) switch
        {
            NativeError.NotFound => new NotFound(path),
            NativeError.Denied => new Denied(path),
            NativeError.Busy => new Locked(path, null),
            _ => new Failed(path, error),
        };
    }

    public CreateFileResult CreateFile(VfsPath path)
    {
        // Without FILE_FLAG_OPEN_REPARSE_POINT, CREATE_NEW at a link to nothing follows it and creates its target
        // (docs/adr/0023 §8); with it, the link itself is the name taken and the create is refused.
        nint handle = Kernel32.CreateFile(
            WindowsPaths.Extended(path.Path),
            Kernel32.GenericWrite,
            0,
            0,
            Kernel32.CreateNew,
            Kernel32.FlagSequentialScan | Kernel32.FlagOpenReparsePoint,
            0);
        if (handle != Kernel32.InvalidHandle)
        {
#pragma warning disable CA2000 // Ownership of the handle passes to the caller with the result.
            return new FileCreated(new WindowsWriteHandle(handle, path));
#pragma warning restore CA2000
        }

        int error = Marshal.GetLastPInvokeError();
        return NativeErrors.Classify(error) switch
        {
            NativeError.Exists => new AlreadyExists(path),
            NativeError.NotFound => new NotFound(path),
            NativeError.Denied => new Denied(path),
            NativeError.NoSpace => new NoSpace(path),
            NativeError.InvalidName => new InvalidName(path),
            NativeError.Busy => new Locked(path, null),
            _ => new Failed(path, error),
        };
    }

    public CreateDirectoryResult CreateDirectory(VfsPath path)
    {
        if (Kernel32.CreateDirectory(WindowsPaths.Extended(path.Path), 0))
        {
            return new DirectoryCreated();
        }

        int error = Marshal.GetLastPInvokeError();
        return NativeErrors.Classify(error) switch
        {
            NativeError.Exists => new AlreadyExists(path),
            NativeError.NotFound => new NotFound(path),
            NativeError.Denied => new Denied(path),
            NativeError.NoSpace => new NoSpace(path),
            NativeError.InvalidName => new InvalidName(path),
            _ => new Failed(path, error),
        };
    }

    public RenameResult Rename(VfsPath source, VfsPath target, RenameMode mode)
    {
        if (mode == RenameMode.Replace && Stat(target).Value is Found { Entry.Kind: FileEntryKind.Directory })
        {
            return new AlreadyExists(target);
        }

        uint flags = mode == RenameMode.Replace ? Kernel32.MoveReplaceExisting : 0;
        if (Kernel32.MoveFileEx(WindowsPaths.Extended(source.Path), WindowsPaths.Extended(target.Path), flags))
        {
            return new Renamed();
        }

        int error = Marshal.GetLastPInvokeError();
        if (NativeErrors.Classify(error) == NativeError.Denied && OnAnotherVolume(source, target))
        {
            // Unverified: a folder moved across volumes may come back as ERROR_ACCESS_DENIED instead of
            // ERROR_NOT_SAME_DEVICE. Reporting it as Denied would stop the engine's copy-and-delete fallback.
            return new CrossDevice();
        }

        return NativeErrors.Classify(error) switch
        {
            NativeError.Exists => new AlreadyExists(target),
            NativeError.CrossDevice => new CrossDevice(),
            NativeError.NotFound => new NotFound(source),
            NativeError.Denied => new Denied(source),
            NativeError.Busy => new Locked(source, null),
            NativeError.InvalidName => new InvalidName(target),
            _ => new Failed(source, error),
        };
    }

    public DeleteResult Delete(VfsPath path)
    {
        if (!TryInformation(path.Path, out ByHandleFileInformation information, out int statError))
        {
            return NativeErrors.Classify(statError) switch
            {
                NativeError.NotFound => new NotFound(path),
                NativeError.Denied => new Denied(path),
                _ => new Failed(path, statError),
            };
        }

        // A folder, or a link to one (junction, directory symlink): RemoveDirectory removes the link itself.
        string extended = WindowsPaths.Extended(path.Path);
        bool folder = (information.FileAttributes & Kernel32.AttributeDirectory) != 0;
        if (folder ? Kernel32.RemoveDirectory(extended) : Kernel32.DeleteFile(extended))
        {
            return new Deleted();
        }

        int error = Marshal.GetLastPInvokeError();
        return NativeErrors.Classify(error) switch
        {
            NativeError.NotFound => new NotFound(path),
            NativeError.NotEmpty => new NotEmpty(path),
            NativeError.Denied => new Denied(path),
            NativeError.Busy => new Locked(path, null),
            _ => new Failed(path, error),
        };
    }

    /// <summary>Whether the source sits on another volume than the target's folder (volume serial numbers).</summary>
    private static bool OnAnotherVolume(VfsPath source, VfsPath target)
    {
        string? folder = Path.GetDirectoryName(target.Path);
        return folder is not null
            && TryInformation(source.Path, out ByHandleFileInformation from, out _)
            && TryInformation(folder, out ByHandleFileInformation to, out _)
            && from.VolumeSerialNumber != to.VolumeSerialNumber;
    }

    private static bool TryInformation(string path, out ByHandleFileInformation information, out int error)
    {
        nint handle = Kernel32.CreateFile(
            WindowsPaths.Extended(path),
            Kernel32.ReadAttributes,
            Kernel32.ShareAll,
            0,
            Kernel32.OpenExisting,
            Kernel32.FlagBackupSemantics | Kernel32.FlagOpenReparsePoint,
            0);
        if (handle == Kernel32.InvalidHandle)
        {
            error = Marshal.GetLastPInvokeError();
            information = default;
            return false;
        }

        bool ok = Kernel32.GetFileInformationByHandle(handle, out information);
        error = ok ? 0 : Marshal.GetLastPInvokeError();
        Kernel32.CloseHandle(handle);
        return ok;
    }

    private static EntrySnapshot Snapshot(VfsPath path, in ByHandleFileInformation information)
    {
        uint attributes = information.FileAttributes;
        FileEntryKind kind = (attributes & Kernel32.AttributeReparsePoint) != 0 ? FileEntryKind.SymbolicLink
            : (attributes & Kernel32.AttributeDirectory) != 0 ? FileEntryKind.Directory
            : FileEntryKind.File;
        FileEntryAttributes traits = FileEntryAttributes.None;
        if (kind == FileEntryKind.SymbolicLink && (attributes & Kernel32.AttributeDirectory) != 0)
        {
            traits |= FileEntryAttributes.LinkToDirectory;
        }

        if ((attributes & Kernel32.AttributeHidden) != 0)
        {
            traits |= FileEntryAttributes.Hidden;
        }

        if ((attributes & Kernel32.AttributeReadOnly) != 0)
        {
            traits |= FileEntryAttributes.ReadOnly;
        }

        if ((attributes & Kernel32.AttributeSystem) != 0)
        {
            traits |= FileEntryAttributes.System;
        }

        long size = kind == FileEntryKind.Directory ? 0 : ((long)information.FileSizeHigh << 32) | information.FileSizeLow;
        long lastWrite = DateTime.FromFileTimeUtc(((long)information.LastWriteHigh << 32) | information.LastWriteLow).Ticks;
        ulong index = ((ulong)information.FileIndexHigh << 32) | information.FileIndexLow;
        return new EntrySnapshot(path, kind, traits, size, lastWrite, null, new EntryIdentity(information.VolumeSerialNumber, index));
    }
}

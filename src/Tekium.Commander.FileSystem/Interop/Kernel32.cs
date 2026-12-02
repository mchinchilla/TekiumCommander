using System.Runtime.InteropServices;

namespace Tekium.Commander.FileSystem.Interop;

/// <summary>
/// Win32 file entry points (docs/adr/0013: P/Invoke on every OS, so expected I/O results are error codes, never
/// exceptions). Unverified until CI runs on Windows. Handles are raw: callers close them with <see cref="CloseHandle"/>.
/// </summary>
internal static partial class Kernel32
{
    private const string Library = "kernel32.dll";

    public const uint GenericRead = 0x8000_0000;
    public const uint GenericWrite = 0x4000_0000;
    public const uint ReadAttributes = 0x80;           // FILE_READ_ATTRIBUTES
    public const uint WriteAttributes = 0x100;         // FILE_WRITE_ATTRIBUTES
    public const uint ShareAll = 0x7;                  // FILE_SHARE_READ | WRITE | DELETE
    public const uint ShareRead = 0x1;
    public const uint CreateNew = 1;                   // CREATE_NEW
    public const uint OpenExisting = 3;                // OPEN_EXISTING
    public const uint FlagBackupSemantics = 0x0200_0000;
    public const uint FlagOpenReparsePoint = 0x0020_0000;
    public const uint FlagSequentialScan = 0x0800_0000;
    public const uint AttributeReadOnly = 0x1;
    public const uint AttributeHidden = 0x2;
    public const uint AttributeSystem = 0x4;
    public const uint AttributeDirectory = 0x10;
    public const uint AttributeReparsePoint = 0x400;
    public const uint MoveReplaceExisting = 0x1;       // MOVEFILE_REPLACE_EXISTING
    public static readonly nint InvalidHandle = -1;

    public const int ErrorFileNotFound = 2;
    public const int ErrorPathNotFound = 3;
    public const int ErrorAccessDenied = 5;
    public const int ErrorNotSameDevice = 17;
    public const int ErrorSharingViolation = 32;
    public const int ErrorLockViolation = 33;
    public const int ErrorHandleDiskFull = 39;
    public const int ErrorFileExists = 80;
    public const int ErrorDiskFull = 112;
    public const int ErrorInvalidName = 123;
    public const int ErrorDirectoryNotEmpty = 145;
    public const int ErrorAlreadyExists = 183;
    public const int ErrorFileNameTooLong = 206;
    public const int ErrorDirectoryName = 267;         // ERROR_DIRECTORY: the name is not a directory
    public const int ErrorDiskQuotaExceeded = 1295;

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport(Library, EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    public static partial nint CreateFile(string path, uint access, uint share, nint security, uint disposition, uint flags, nint template);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport(Library, EntryPoint = "CloseHandle", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool CloseHandle(nint handle);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport(Library, EntryPoint = "GetFileInformationByHandle", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetFileInformationByHandle(nint handle, out ByHandleFileInformation information);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport(Library, EntryPoint = "ReadFile", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ReadFile(nint handle, Span<byte> buffer, uint count, out uint read, nint overlapped);

    /// <summary>Reads at the offset in <paramref name="overlapped"/>; on a synchronous handle it still moves the pointer.</summary>
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport(Library, EntryPoint = "ReadFile", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ReadFileAt(nint handle, Span<byte> buffer, uint count, out uint read, ref ReadOffset overlapped);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport(Library, EntryPoint = "WriteFile", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool WriteFile(nint handle, ReadOnlySpan<byte> buffer, uint count, out uint written, nint overlapped);

    /// <summary>Sets only the last write time (FILETIME as one 64-bit value); creation and access stay.</summary>
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport(Library, EntryPoint = "SetFileTime", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetFileTime(nint handle, nint creation, nint access, in long lastWrite);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport(Library, EntryPoint = "MoveFileExW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool MoveFileEx(string from, string to, uint flags);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport(Library, EntryPoint = "CreateDirectoryW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool CreateDirectory(string path, nint security);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport(Library, EntryPoint = "DeleteFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DeleteFile(string path);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport(Library, EntryPoint = "RemoveDirectoryW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool RemoveDirectory(string path);

    /// <summary>The handle's path with links followed, in the <c>\\?\</c> form. Returns the length, or the size needed. UTF-16 as <c>ushort</c>: a <c>char</c> span is not blittable for the generator.</summary>
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport(Library, EntryPoint = "GetFinalPathNameByHandleW", SetLastError = true)]
    public static partial uint GetFinalPathNameByHandle(nint handle, Span<ushort> path, uint length, uint flags);
}

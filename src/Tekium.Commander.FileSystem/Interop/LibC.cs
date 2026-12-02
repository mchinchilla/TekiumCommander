using System.Runtime.InteropServices;

namespace Tekium.Commander.FileSystem.Interop;

/// <summary>libc entry points. Source-generated marshalling only (invariant 1: <c>LibraryImport</c>, never <c>DllImport</c>).</summary>
internal static partial class LibC
{
    // CA5392: every import pins the search to system locations; libc must never resolve from the app directory.
    private const string Library = "libc";

    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Library, EntryPoint = "open", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    public static partial int Open(string path, int flags);

    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Library, EntryPoint = "openat", SetLastError = true)]
    public static partial int OpenAt(int directoryDescriptor, ReadOnlySpan<byte> nullTerminatedName, int flags);

    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Library, EntryPoint = "close", SetLastError = true)]
    public static partial int Close(int descriptor);

    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Library, EntryPoint = "getattrlistbulk", SetLastError = true)]
    public static partial int GetAttrListBulk(int directoryDescriptor, ref AttrList attributes, Span<byte> buffer, nuint bufferSize, ulong options);

    // ---- files (docs/adr/0013) ----

    /// <summary>macOS arm64 <c>lstat</c> (64-bit inodes are the only ABI there).</summary>
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Library, EntryPoint = "lstat", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    public static partial int LStatArm64(string path, Span<byte> buffer);

    /// <summary>macOS x64 <c>lstat</c>: the 64-bit inode variant carries the suffix.</summary>
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Library, EntryPoint = "lstat$INODE64", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    public static partial int LStatX64(string path, Span<byte> buffer);

    /// <summary>Linux <c>statx</c> (glibc 2.28+): one layout on every architecture.</summary>
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Library, EntryPoint = "statx", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    public static partial int Statx(int directoryDescriptor, string path, int flags, uint mask, Span<byte> buffer);

    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Library, EntryPoint = "read", SetLastError = true)]
    public static partial nint Read(int descriptor, Span<byte> buffer, nuint count);

    /// <summary>Reads at an offset without moving the descriptor's position.</summary>
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Library, EntryPoint = "pread", SetLastError = true)]
    public static partial nint PRead(int descriptor, Span<byte> buffer, nuint count, long offset);

    /// <summary>off_t is 64-bit on every supported Unix (macOS, 64-bit Linux).</summary>
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Library, EntryPoint = "lseek", SetLastError = true)]
    public static partial long LSeek(int descriptor, long offset, int whence);

    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Library, EntryPoint = "write", SetLastError = true)]
    public static partial nint Write(int descriptor, ReadOnlySpan<byte> buffer, nuint count);

    /// <summary>
    /// <c>open</c> with a mode, where variadic arguments travel like fixed ones: Linux (any architecture) and macOS x64.
    /// Not on macOS arm64: see <see cref="OpenWithModeAppleArm64"/>.
    /// </summary>
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Library, EntryPoint = "open", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    public static partial int OpenWithMode(string path, int flags, int mode);

    /// <summary>
    /// <c>open</c> with a mode on macOS arm64. Apple's arm64 ABI passes every variadic argument on the stack, while a
    /// fixed-argument declaration puts the third argument in a register, where <c>open</c> never looks. Six unused
    /// integers fill the remaining argument registers (x2–x7), so <paramref name="mode"/> lands in the first stack slot,
    /// where <c>va_arg</c> reads it. 64-bit so the whole slot is written.
    /// </summary>
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Library, EntryPoint = "open", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    public static partial int OpenWithModeAppleArm64(string path, int flags, long x2, long x3, long x4, long x5, long x6, long x7, long mode);

    /// <summary>macOS rename with flags (<c>RENAME_EXCL</c>: atomic no-replace).</summary>
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Library, EntryPoint = "renamex_np", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    public static partial int RenameExtended(string from, string to, uint flags);

    /// <summary>Linux rename with flags (<c>RENAME_NOREPLACE</c>: atomic no-replace), glibc 2.28+.</summary>
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Library, EntryPoint = "renameat2", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    public static partial int RenameAt2(int fromDirectory, string from, int toDirectory, string to, uint flags);

    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Library, EntryPoint = "rename", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    public static partial int Rename(string from, string to);

    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Library, EntryPoint = "link", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    public static partial int Link(string existing, string created);

    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Library, EntryPoint = "unlink", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    public static partial int Unlink(string path);

    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Library, EntryPoint = "rmdir", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    public static partial int RemoveDirectory(string path);

    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Library, EntryPoint = "mkdir", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    public static partial int MakeDirectory(string path, int mode);

    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Library, EntryPoint = "fchmod", SetLastError = true)]
    public static partial int FChmod(int descriptor, int mode);

    /// <summary>Sets access and modification times: two <c>timespec</c>, each (seconds, nanoseconds) as 64-bit.</summary>
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Library, EntryPoint = "futimens", SetLastError = true)]
    public static partial int FUtimens(int descriptor, ReadOnlySpan<long> times);

    /// <summary>
    /// Follows every link in a path. <paramref name="resolved"/> must hold PATH_MAX bytes (1024 on macOS, 4096 on
    /// Linux). macOS headers rename it to the conforming variant on both architectures.
    /// </summary>
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Library, EntryPoint = "realpath$DARWIN_EXTSN", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    public static partial nint RealPathMac(string path, Span<byte> resolved);

    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Library, EntryPoint = "realpath", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    public static partial nint RealPathLinux(string path, Span<byte> resolved);

    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Library, EntryPoint = "getuid")]
    public static partial uint GetUserId();
}

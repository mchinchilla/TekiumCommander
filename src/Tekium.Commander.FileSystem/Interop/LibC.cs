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
}

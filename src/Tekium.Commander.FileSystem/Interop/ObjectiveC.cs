using System.Runtime.InteropServices;

namespace Tekium.Commander.FileSystem.Interop;

/// <summary>
/// The Objective-C runtime, for the few Foundation calls with no libc equivalent (the trash: docs/adr/0013). Each
/// <c>objc_msgSend</c> declaration is that function cast to one method's exact signature, which is how C calls it too:
/// declare one per signature, never a variadic one.
/// </summary>
internal static partial class ObjectiveC
{
    private const string Library = "/usr/lib/libobjc.A.dylib";

    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Library, EntryPoint = "objc_getClass", StringMarshalling = StringMarshalling.Utf8)]
    public static partial nint GetClass(string name);

    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Library, EntryPoint = "sel_registerName", StringMarshalling = StringMarshalling.Utf8)]
    public static partial nint Selector(string name);

    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Library, EntryPoint = "objc_autoreleasePoolPush")]
    public static partial nint PushPool();

    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Library, EntryPoint = "objc_autoreleasePoolPop")]
    public static partial void PopPool(nint pool);

    /// <summary><c>id (id, SEL)</c>: getters such as <c>defaultManager</c>, <c>path</c>, <c>domain</c>, <c>UTF8String</c>.</summary>
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    public static partial nint Send(nint receiver, nint selector);

    /// <summary><c>id (id, SEL, id)</c>: <c>fileURLWithPath:</c>.</summary>
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    public static partial nint Send(nint receiver, nint selector, nint argument);

    /// <summary><c>id (id, SEL, const char*)</c>: <c>stringWithUTF8String:</c>.</summary>
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Library, EntryPoint = "objc_msgSend", StringMarshalling = StringMarshalling.Utf8)]
    public static partial nint SendUtf8(nint receiver, nint selector, string argument);

    /// <summary><c>NSInteger (id, SEL)</c>: <c>-[NSError code]</c>.</summary>
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    public static partial nint SendInteger(nint receiver, nint selector);

    /// <summary><c>BOOL (id, SEL, id, id*, NSError**)</c>: <c>trashItemAtURL:resultingItemURL:error:</c>.</summary>
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    [return: MarshalAs(UnmanagedType.U1)]
    public static partial bool SendTrash(nint receiver, nint selector, nint url, out nint resultingUrl, out nint error);
}

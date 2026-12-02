using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.FileSystem.Reading;

/// <summary>
/// Maps the native error from opening a directory to a <see cref="ListResult"/> case.
/// Unix codes are errno (same values on macOS and Linux for these). Windows codes are Win32 errors;
/// that mapping is unverified until CI runs on Windows.
/// </summary>
internal static class OpenErrors
{
    private const int UnixPermissionDenied = 1;   // EPERM
    private const int UnixNotFound = 2;           // ENOENT
    private const int UnixAccessDenied = 13;      // EACCES
    private const int UnixNotADirectory = 20;     // ENOTDIR

    private const int WinFileNotFound = 2;        // ERROR_FILE_NOT_FOUND
    private const int WinPathNotFound = 3;        // ERROR_PATH_NOT_FOUND
    private const int WinAccessDenied = 5;        // ERROR_ACCESS_DENIED
    private const int WinDirectoryInvalid = 267;  // ERROR_DIRECTORY

    public static ListResult Classify(VfsPath path, int nativeErrorCode) =>
        OperatingSystem.IsWindows() ? Windows(path, nativeErrorCode) : Unix(path, nativeErrorCode);

    private static ListResult Unix(VfsPath path, int code) => code switch
    {
        UnixNotFound => new NotFound(path),
        UnixNotADirectory => new NotADirectory(path),
        UnixAccessDenied or UnixPermissionDenied => new Denied(path),
        _ => new Failed(path, code),
    };

    private static ListResult Windows(VfsPath path, int code) => code switch
    {
        WinFileNotFound or WinPathNotFound => new NotFound(path),
        WinDirectoryInvalid => new NotADirectory(path),
        WinAccessDenied => new Denied(path),
        _ => new Failed(path, code),
    };
}

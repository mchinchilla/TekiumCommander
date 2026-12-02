using Tekium.Commander.FileSystem.Interop;

namespace Tekium.Commander.FileSystem.Files;

/// <summary>Classifies errno (macOS, Linux) and Win32 errors. Values from the headers: see <see cref="UnixConstants"/>.</summary>
internal static class NativeErrors
{
    public static NativeError Classify(int code) => OperatingSystem.IsWindows() ? Windows(code) : Unix(code);

    private static NativeError Unix(int code)
    {
        if (code == UnixConstants.ErrorNotFound)
        {
            return NativeError.NotFound;
        }

        if (code is UnixConstants.ErrorAccess or UnixConstants.ErrorPermission or UnixConstants.ErrorReadOnlyVolume)
        {
            return NativeError.Denied;
        }

        if (code == UnixConstants.ErrorExists)
        {
            return NativeError.Exists;
        }

        if (code == UnixConstants.ErrorNoSpace || code == UnixConstants.ErrorQuota)
        {
            return NativeError.NoSpace;
        }

        if (code == UnixConstants.ErrorNameTooLong || code == UnixConstants.ErrorIllegalSequence)
        {
            return NativeError.InvalidName;
        }

        if (code == UnixConstants.ErrorNotEmpty)
        {
            return NativeError.NotEmpty;
        }

        if (code == UnixConstants.ErrorCrossDevice)
        {
            return NativeError.CrossDevice;
        }

        if (code is UnixConstants.ErrorBusy or UnixConstants.ErrorTextBusy)
        {
            return NativeError.Busy;
        }

        if (code == UnixConstants.ErrorNotADirectory)
        {
            return NativeError.NotADirectory;
        }

        if (code == UnixConstants.ErrorIsADirectory)
        {
            return NativeError.IsADirectory;
        }

        if (code == UnixConstants.ErrorInterrupted)
        {
            return NativeError.Interrupted;
        }

        if (code == UnixConstants.ErrorNotSupported || code == UnixConstants.ErrorNoSystemCall)
        {
            return NativeError.Unsupported;
        }

        return NativeError.Other;
    }

    private static NativeError Windows(int code) => code switch
    {
        Kernel32.ErrorFileNotFound or Kernel32.ErrorPathNotFound => NativeError.NotFound,
        Kernel32.ErrorAccessDenied => NativeError.Denied,
        Kernel32.ErrorFileExists or Kernel32.ErrorAlreadyExists => NativeError.Exists,
        Kernel32.ErrorDiskFull or Kernel32.ErrorHandleDiskFull or Kernel32.ErrorDiskQuotaExceeded => NativeError.NoSpace,
        Kernel32.ErrorInvalidName or Kernel32.ErrorFileNameTooLong => NativeError.InvalidName,
        Kernel32.ErrorDirectoryNotEmpty => NativeError.NotEmpty,
        Kernel32.ErrorNotSameDevice => NativeError.CrossDevice,
        Kernel32.ErrorSharingViolation or Kernel32.ErrorLockViolation => NativeError.Busy,
        Kernel32.ErrorDirectoryName => NativeError.NotADirectory,
        _ => NativeError.Other,
    };
}

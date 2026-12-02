namespace Tekium.Commander.FileSystem.Files;

/// <summary>What a native error code means, across errno and Win32. Each operation maps these to its own union.</summary>
internal enum NativeError
{
    Other,
    NotFound,
    Denied,
    Exists,
    NoSpace,
    InvalidName,
    NotEmpty,
    CrossDevice,
    Busy,
    NotADirectory,
    IsADirectory,
    Interrupted,
    Unsupported,
}

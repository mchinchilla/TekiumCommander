namespace Tekium.Commander.Abstractions.Listing;

/// <summary>Any other OS error, kept with its native code for logs and diagnosis.</summary>
/// <param name="Path">The path that was requested.</param>
/// <param name="NativeErrorCode">errno on Unix, Win32 error on Windows.</param>
public readonly record struct Failed(VfsPath Path, int NativeErrorCode);

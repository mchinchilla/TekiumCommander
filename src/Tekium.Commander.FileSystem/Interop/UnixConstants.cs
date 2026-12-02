namespace Tekium.Commander.FileSystem.Interop;

/// <summary>
/// Flags and errno values that differ between macOS and Linux, read from each OS's headers (macOS SDK 27.2; Debian
/// trixie glibc 2.41, aarch64; the flags used here are the same on x86_64 Linux). Only flags common to both Linux
/// architectures are used: O_NOFOLLOW and O_DIRECTORY are not.
/// </summary>
internal static class UnixConstants
{
    public static readonly bool IsMac = OperatingSystem.IsMacOS();

    public const int OpenReadOnly = 0;
    public const int OpenWriteOnly = 1;
    public static readonly int OpenCreate = IsMac ? 0x200 : 0x40;
    public static readonly int OpenExclusive = IsMac ? 0x800 : 0x80;
    public static readonly int OpenCloseOnExec = IsMac ? 0x0100_0000 : 0x8_0000;

    public const int SeekSet = 0;               // same on macOS and Linux
    public const int SeekEnd = 2;

    public const int ErrorPermission = 1;       // EPERM
    public const int ErrorNotFound = 2;         // ENOENT
    public const int ErrorInterrupted = 4;      // EINTR
    public const int ErrorAccess = 13;          // EACCES
    public const int ErrorBusy = 16;            // EBUSY
    public const int ErrorExists = 17;          // EEXIST
    public const int ErrorCrossDevice = 18;     // EXDEV
    public const int ErrorNotADirectory = 20;   // ENOTDIR
    public const int ErrorIsADirectory = 21;    // EISDIR
    public const int ErrorInvalid = 22;         // EINVAL
    public const int ErrorTextBusy = 26;        // ETXTBSY
    public const int ErrorNoSpace = 28;         // ENOSPC
    public const int ErrorReadOnlyVolume = 30;  // EROFS
    public static readonly int ErrorNameTooLong = IsMac ? 63 : 36;
    public static readonly int ErrorNotEmpty = IsMac ? 66 : 39;
    public static readonly int ErrorQuota = IsMac ? 69 : 122;
    public static readonly int ErrorIllegalSequence = IsMac ? 92 : 84;
    public static readonly int ErrorNotSupported = IsMac ? 45 : 95;
    public static readonly int ErrorNoSystemCall = IsMac ? 78 : 38;

    public const int TypeMask = 0xF000;        // S_IFMT
    public const int TypeRegular = 0x8000;     // S_IFREG
    public const int TypeDirectory = 0x4000;   // S_IFDIR
    public const int TypeLink = 0xA000;        // S_IFLNK
    public const int OwnerWrite = 0x80;        // S_IWUSR
    public const int PermissionBits = 0xFFF;   // 07777

    public const uint MacRenameExclusive = 4;          // RENAME_EXCL
    public const uint MacFlagHidden = 0x8000;          // UF_HIDDEN
    public const int MacStatSize = 144;
    public const int MacStatDevice = 0;                 // int32
    public const int MacStatMode = 4;                   // uint16
    public const int MacStatInode = 8;                  // uint64
    public const int MacStatModified = 48;              // timespec: int64 sec, int64 nsec
    public const int MacStatSize64 = 96;                // int64
    public const int MacStatFlags = 116;                // uint32

    public const int LinuxAtCurrentDirectory = -100;    // AT_FDCWD
    public const int LinuxAtNoFollow = 0x100;           // AT_SYMLINK_NOFOLLOW
    public const uint LinuxRenameNoReplace = 1;         // RENAME_NOREPLACE
    public const uint LinuxStatxBasic = 0x7FF;          // STATX_BASIC_STATS
    public const int LinuxStatxSize = 256;
    public const int LinuxStatxMode = 28;               // uint16
    public const int LinuxStatxInode = 32;              // uint64
    public const int LinuxStatxSize64 = 40;             // uint64
    public const int LinuxStatxModified = 112;          // int64 sec, uint32 nsec
    public const int LinuxStatxDeviceMajor = 136;       // uint32
    public const int LinuxStatxDeviceMinor = 140;       // uint32

    public const long TimeOmit = -2;                    // UTIME_OMIT on macOS; Linux value below
    public const long LinuxTimeOmit = 0x3FFF_FFFE;
}
